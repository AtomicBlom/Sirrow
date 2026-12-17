using System.Runtime.InteropServices;

namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// The iPhone's and iPad's audio output: a RemoteIO audio unit taking 32-bit float interleaved stereo at the session's own
/// rate (or the rate the options ask for, which the unit converts from), with the session's buffer asked for at
/// <see cref="DefaultBufferFrames"/> unless the options say otherwise. The unit calls back on its own real-time thread
/// with the output's buffer, and the mixer renders straight into it. When an interruption ends (a call, an alarm), the
/// session is made active again and the unit started again, if it was playing.
/// </summary>
internal sealed unsafe class RemoteIODevice : IAudioDevice
{
	/// <summary>
	/// The buffer asked for where the options name none: 256 frames, 5.3 ms at 48 kHz, about what the AAudio output's two
	/// bursts come to. iOS would run a smaller one on most hardware; this leaves the mixer room on an older device.
	/// </summary>
	private const int DefaultBufferFrames = 256;
	// The most frames the unit may ask for at once: iOS asks for more with the screen locked, up to 4096
	private const uint MaximumFramesPerSlice = 4096;
	private const uint OutputIsSilence = 16; // kAudioUnitRenderAction_OutputIsSilence
	private const string LogTag = "[Sirrow]";

	private readonly object _gate = new(); // the game thread's and the interruption's; never taken on the audio thread
	private GCHandle _self;
	private nint _unit;
	private IAudioRenderer? _renderer;
	private bool _running; // asked to play, by Start and Resume, until Pause
	private bool _started; // the unit is playing: false while an interruption holds it
	private bool _disposed;

	private RemoteIODevice()
	{
	}

	public string Backend => "RemoteIO";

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
		var device = new RemoteIODevice();
		try
		{
			reason = device.Open(options, category);
			if (reason.Length == 0)
				return device;
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
		{
			reason = $"AudioToolbox or AVFAudio would not load: {ex.Message}";
		}
		device.Dispose();
		return null;
	}

	// Sets the session up and opens the unit; "" on success, else why not
	private string Open(AudioOptions options, IOSAudioCategory category)
	{
		var askedRate = options.SampleRate > 0 ? options.SampleRate : 48_000;
		var askedFrames = options.BufferFrames > 0 ? options.BufferFrames : DefaultBufferFrames;
		var failure = AudioSession.Activate(category, options.SampleRate, askedFrames / (double)askedRate);
		if (failure.Length != 0)
			return failure;
		SampleRate = options.SampleRate > 0 ? options.SampleRate : (int)Math.Round(AudioSession.SampleRate);
		if (SampleRate <= 0)
			return "the audio session reports no sample rate";
		BufferFrames = (int)Math.Round(AudioSession.IOBufferDuration * SampleRate);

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

		_self = GCHandle.Alloc(this);
		var callback = new AudioToolbox.RenderCallback { Proc = &OnRender, RefCon = GCHandle.ToIntPtr(_self) };
		status = AudioToolbox.AudioUnitSetProperty(unit, AudioToolbox.PropertySetRenderCallback, AudioToolbox.ScopeInput, 0, &callback, (uint)sizeof(AudioToolbox.RenderCallback));
		if (status != AudioToolbox.NoErr)
			return $"the RemoteIO audio unit would not take its render callback: {AudioToolbox.Text(status)}";
		status = AudioToolbox.AudioUnitInitialize(unit);
		if (status != AudioToolbox.NoErr)
			return $"the RemoteIO audio unit would not initialize: {AudioToolbox.Text(status)}";

		Name = $"{AudioSession.OutputName}, {SampleRate} Hz, {BufferFrames}-frame buffer";
		AudioSession.Observe(Interrupted);
		return "";
	}

	public void Start(IAudioRenderer renderer)
	{
		ArgumentNullException.ThrowIfNull(renderer);
		if (_renderer is not null)
			throw new InvalidOperationException("The device has already been started.");
		Volatile.Write(ref _renderer, renderer);
		Resume();
	}

	public void Pause()
	{
		lock (_gate)
		{
			_running = false;
			StopLocked();
		}
	}

	public void Resume()
	{
		lock (_gate)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			_running = true;
			var failure = StartLocked();
			if (failure.Length != 0)
				throw new InvalidOperationException(failure);
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed)
				return;
			_disposed = true;
			_running = false;
			AudioSession.Observe(null);
			if (_unit != 0)
			{
				StopLocked();
				AudioToolbox.AudioUnitUninitialize(_unit);
				AudioToolbox.AudioComponentInstanceDispose(_unit); // after which the unit makes no callback
				_unit = 0;
				AudioSession.Deactivate();
			}
			if (_self.IsAllocated)
				_self.Free();
		}
	}

	// Starts the unit, making the session active first (an interruption may have taken it); "" on success, else why not.
	// Under _gate
	private string StartLocked()
	{
		if (_started)
			return "";
		var failure = AudioSession.Reactivate();
		if (failure.Length != 0)
			return failure;
		var status = AudioToolbox.AudioOutputUnitStart(_unit);
		if (status != AudioToolbox.NoErr)
			return $"the RemoteIO audio unit would not start: {AudioToolbox.Text(status)}";
		_started = true;
		return "";
	}

	private void StopLocked()
	{
		if (!_started)
			return;
		AudioToolbox.AudioOutputUnitStop(_unit);
		_started = false;
	}

	// The session's interruption, on the thread iOS posts it from: as it begins iOS has stopped the unit; as it ends the
	// unit plays again if the app still wants it to
	private void Interrupted(bool began)
	{
		lock (_gate)
		{
			if (_disposed)
				return;
			if (began)
			{
				_started = false;
				Console.Error.WriteLine($"{LogTag} the audio session was interrupted, so the app is silent until it ends");
				return;
			}
			if (!_running)
				return;
			var failure = StartLocked();
			Console.Error.WriteLine(failure.Length == 0
				? $"{LogTag} the audio session's interruption ended; playing again on {AudioSession.OutputName}"
				: $"{LogTag} the audio session's interruption ended, but the output would not start again, so the app is silent: {failure}");
		}
	}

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
