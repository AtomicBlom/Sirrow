using System.Runtime.InteropServices;

namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// The iPhone's and iPad's audio output: a RemoteIO audio unit taking 32-bit float interleaved stereo at the session's own
/// rate (or the rate the options ask for, which the unit converts from), with the session's buffer asked for at
/// <see cref="DefaultBufferFrames"/> unless the options say otherwise. The unit calls back on its own real-time thread
/// with the output's buffer, and the mixer renders straight into it. When it plays is <see cref="RemoteIOLifecycle"/>'s to
/// decide, from the app's requests and the session's events. After a reset of the media services the unit is made again
/// at the same rate, so the engine's clips stay right.
/// </summary>
internal sealed unsafe class RemoteIODevice : IAudioDevice, IRemoteIOUnit
{
	/// <summary>
	/// The buffer asked for where the options name none: 256 frames, 5.3 ms at 48 kHz, about what the AAudio output's two
	/// bursts come to. iOS would run a smaller one on most hardware; this leaves the mixer room on an older device.
	/// </summary>
	private const int DefaultBufferFrames = 256;
	// The rate asked for, and taken, where neither the options nor the session give one; the unit converts to the output's
	private const int FallbackSampleRate = 48_000;
	// The most frames the unit may ask for at once: iOS asks for more with the screen locked, up to 4096
	private const uint MaximumFramesPerSlice = 4096;
	private const uint OutputIsSilence = 16; // kAudioUnitRenderAction_OutputIsSilence

	private readonly AudioOptions _options;
	private readonly IOSAudioCategory _category;
	private readonly RemoteIOLifecycle _lifecycle;
	private readonly Action<SessionEvent> _sessionEvent;
	private GCHandle _self;
	private nint _unit;
	private IAudioRenderer? _renderer;
	private bool _joined; // holds the session (AudioSession.Join), so gives it back as it closes

	private RemoteIODevice(AudioOptions options, IOSAudioCategory category)
	{
		_options = options;
		_category = category;
		_lifecycle = new RemoteIOLifecycle(this);
		_sessionEvent = _lifecycle.Handle;
	}

	public string Backend => "RemoteIO";

	/// <summary>The output the session plays to, its rate and its buffer: read again as the route changes and as the unit starts.</summary>
	public string Name { get; private set; } = "";

	public int SampleRate { get; private set; }

	public int BufferFrames { get; private set; }

	/// <summary>Opens the output for <paramref name="options"/> in <paramref name="category"/>, or returns null with the reason.</summary>
	public static RemoteIODevice? TryOpen(AudioOptions options, IOSAudioCategory category, out string reason)
	{
		ArgumentNullException.ThrowIfNull(options);
		if (!OperatingSystem.IsIOS())
		{
			reason = "RemoteIO is the output of iOS and iPadOS, and this is neither";
			return null;
		}
		if (!AppleLibraries.TryLoad(out reason))
			return null;
		var device = new RemoteIODevice(options, category);
		try
		{
			reason = device.Open();
			if (reason.Length == 0)
				return device;
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or TypeInitializationException)
		{
			// An export missing: the interop types read theirs as they first run, so it arrives wrapped
			reason = $"AudioToolbox or AVFAudio would not load: {(ex.InnerException ?? ex).Message}";
		}
		device.Dispose();
		return null;
	}

	// Sets the session up and makes the unit; "" on success, else why not. A session iOS won't make active yet is no
	// failure: the lifecycle starts the unit once it can
	private string Open()
	{
		var askedRate = _options.SampleRate > 0 ? _options.SampleRate : FallbackSampleRate;
		var askedFrames = _options.BufferFrames > 0 ? _options.BufferFrames : DefaultBufferFrames;
		var failure = AudioSession.Configure(_category, _options.SampleRate, askedFrames / (double)askedRate);
		if (failure.Length != 0)
			return failure;
		AudioSession.Join(_sessionEvent);
		_joined = true;

		// Active, the session reports the rate iOS chose for it; refused, the output's rate as it is now. The unit takes
		// either and converts as the output changes, so the engine's rate never does
		AudioSession.Activate();
		var sessionRate = (int)Math.Round(AudioSession.SampleRate);
		SampleRate = _options.SampleRate > 0 ? _options.SampleRate : sessionRate > 0 ? sessionRate : FallbackSampleRate;

		_self = GCHandle.Alloc(this);
		failure = MakeUnit();
		if (failure.Length != 0)
			return failure;
		Describe();
		return "";
	}

	// Makes and initializes a RemoteIO unit at SampleRate, calling OnRender; "" on success, else why not, with what was
	// made left in _unit for DisposeUnit
	private string MakeUnit()
	{
		var description = new AudioToolbox.ComponentDescription
		{
			Type = AudioToolbox.TypeOutput,
			SubType = AudioToolbox.SubTypeRemoteIO,
			Manufacturer = AudioToolbox.ManufacturerApple,
		};
		var component = AudioToolbox.AudioComponentFindNext(0, &description);
		if (component == 0)
			return "iOS has no RemoteIO audio unit";
		nint unit;
		var status = AudioToolbox.AudioComponentInstanceNew(component, &unit);
		if (status != AudioToolbox.NoErr)
			return $"the RemoteIO audio unit would not open: {AudioToolbox.Text(status)}";
		_unit = unit;

		var format = new AudioToolbox.StreamDescription
		{
			SampleRate = SampleRate,
			FormatId = AudioToolbox.FormatLinearPcm,
			FormatFlags = AudioToolbox.FormatFlagIsFloat | AudioToolbox.FormatFlagIsPacked,
			BytesPerPacket = 2 * sizeof(float),
			FramesPerPacket = 1,
			BytesPerFrame = 2 * sizeof(float),
			ChannelsPerFrame = 2,
			BitsPerChannel = 8 * sizeof(float),
		};
		status = AudioToolbox.AudioUnitSetProperty(unit, AudioToolbox.PropertyStreamFormat, AudioToolbox.ScopeInput, 0, &format, (uint)sizeof(AudioToolbox.StreamDescription));
		if (status != AudioToolbox.NoErr)
			return $"the RemoteIO audio unit would not take float stereo at {SampleRate} Hz: {AudioToolbox.Text(status)}";
		var maximumFrames = MaximumFramesPerSlice;
		status = AudioToolbox.AudioUnitSetProperty(unit, AudioToolbox.PropertyMaximumFramesPerSlice, AudioToolbox.ScopeGlobal, 0, &maximumFrames, sizeof(uint));
		if (status != AudioToolbox.NoErr)
			return $"the RemoteIO audio unit would not take {MaximumFramesPerSlice} frames at once: {AudioToolbox.Text(status)}";

		var callback = new AudioToolbox.RenderCallback { Proc = &OnRender, RefCon = GCHandle.ToIntPtr(_self) };
		status = AudioToolbox.AudioUnitSetProperty(unit, AudioToolbox.PropertySetRenderCallback, AudioToolbox.ScopeInput, 0, &callback, (uint)sizeof(AudioToolbox.RenderCallback));
		if (status != AudioToolbox.NoErr)
			return $"the RemoteIO audio unit would not take its render callback: {AudioToolbox.Text(status)}";
		status = AudioToolbox.AudioUnitInitialize(unit);
		if (status != AudioToolbox.NoErr)
			return $"the RemoteIO audio unit would not initialize: {AudioToolbox.Text(status)}";
		return "";
	}

	private void DisposeUnit()
	{
		if (_unit == 0)
			return;
		AudioToolbox.AudioUnitUninitialize(_unit);
		AudioToolbox.AudioComponentInstanceDispose(_unit); // after which the unit makes no callback
		_unit = 0;
	}

	// The session's rate and buffer as it runs them now, and the output it plays to
	private void Describe()
	{
		BufferFrames = (int)Math.Round(AudioSession.IOBufferDuration * SampleRate);
		Name = $"{AudioSession.OutputName}, {SampleRate} Hz, {BufferFrames}-frame buffer";
	}

	public void Start(IAudioRenderer renderer)
	{
		ArgumentNullException.ThrowIfNull(renderer);
		ObjectDisposedException.ThrowIf(_lifecycle.IsClosed, this);
		if (_renderer is not null)
			throw new InvalidOperationException("The device has already been started.");
		Volatile.Write(ref _renderer, renderer);
		_lifecycle.Resume();
	}

	public void Pause() => _lifecycle.Pause();

	/// <summary>
	/// Plays again after <see cref="Pause"/>. Where iOS won't make the session active yet (a call holds it, the app is
	/// still in the background), the output stays silent and starts at the next chance, rather than throw.
	/// </summary>
	public void Resume()
	{
		ObjectDisposedException.ThrowIf(_lifecycle.IsClosed, this);
		_lifecycle.Resume();
	}

	public void Dispose()
	{
		// Stopped for good first: after Close no event reaches the unit, so it can go
		if (!_lifecycle.Close())
			return;
		DisposeUnit();
		if (_joined)
		{
			_joined = false;
			AudioSession.Leave(_sessionEvent); // the last output to close gives the session back
		}
		if (_self.IsAllocated)
			_self.Free();
	}

	string IRemoteIOUnit.Activate() => AudioSession.Activate();

	string IRemoteIOUnit.Start()
	{
		var status = AudioToolbox.AudioOutputUnitStart(_unit);
		return status == AudioToolbox.NoErr ? "" : $"the RemoteIO audio unit would not start: {AudioToolbox.Text(status)}";
	}

	void IRemoteIOUnit.Stop() => AudioToolbox.AudioOutputUnitStop(_unit);

	string IRemoteIOUnit.Rebuild()
	{
		DisposeUnit();
		return MakeUnit();
	}

	void IRemoteIOUnit.Describe() => Describe();

	void IRemoteIOUnit.Log(string message) => AudioSession.Log(message);

	// The unit's real-time thread: fill the output's buffer, `frames` frames of interleaved stereo
	[UnmanagedCallersOnly]
	private static int OnRender(nint refCon, uint* flags, void* timeStamp, uint bus, uint frames, AudioToolbox.BufferList* data)
	{
		var device = (RemoteIODevice)GCHandle.FromIntPtr(refCon).Target!;
		var buffer = data->First;
		var samples = Math.Min((int)frames * 2, (int)(buffer.DataByteSize / sizeof(float)));
		var output = new Span<float>(buffer.Data, samples);
		var renderer = Volatile.Read(ref device._renderer);
		if (renderer is null)
		{
			output.Clear();
			*flags |= OutputIsSilence;
		}
		else
		{
			renderer.Render(output);
		}
		return AudioToolbox.NoErr;
	}
}
