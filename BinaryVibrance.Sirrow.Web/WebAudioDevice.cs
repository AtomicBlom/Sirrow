using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace BinaryVibrance.Sirrow.Web;

/// <summary>
/// The browser's audio output: an AudioWorklet (<c>sirrow-audio.js</c>) playing the mix a lead of <see cref="BufferFrames"/>
/// ahead of the speaker. The mixer can't run in the worklet (the .NET runtime doesn't live on the browser's audio thread),
/// so it runs on a .NET thread, one of two ways:
/// <list type="bullet">
/// <item>Where the runtime is threaded (its memory a SharedArrayBuffer, the page cross-origin isolated): on a thread of the
/// device's own, into a ring in the runtime's memory that the worklet reads in place (<see cref="WebAudioRing"/>). The
/// frame's thread does no mixing, and nothing passes through the page's thread. The lead rides out that thread's stalls.</item>
/// <item>Otherwise: on the frame's thread, in <see cref="Pump"/>, each frame's samples posted through the page to the
/// worklet. The lead rides out a late frame and the time a post spends reaching the worklet.</item>
/// </list>
/// </summary>
/// <remarks>
/// A browser lets a page make sound only after the player's first click, tap or key; until then the device keeps the mix's
/// time (voices advance and end) and sends nothing.
/// </remarks>
[SupportedOSPlatform("browser")]
internal sealed partial class WebAudioDevice : IAudioDevice
{
	internal const string Module = "sirrow-audio";
	private const int DefaultRate = 48_000;
	// The leads at 48 kHz. A post reaches the worklet some 40 ms after it is counted as sent, so posted samples need 100 ms;
	// the ring's only wait is its own thread's
	private const int RingLeadFrames = 1_920;   // 40 ms
	private const int PostedLeadFrames = 4_800; // 100 ms
	private const int ChunkFrames = 1024;

	private readonly float[] _chunk = new float[ChunkFrames * 2];
	private readonly bool _shared;
	private IAudioRenderer? _renderer;
	private WebAudioRing? _ring;
	private double _owed; // frames of mix time to keep while the output can't be heard
	private bool _paused;
	private bool _disposed;

	public WebAudioDevice(AudioOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);
		SampleRate = AudioOpen(options.SampleRate > 0 ? options.SampleRate : DefaultRate);
		_shared = AudioRingSupported();
		var lead = _shared ? RingLeadFrames : PostedLeadFrames;
		BufferFrames = options.BufferFrames > 0 ? options.BufferFrames : SampleRate * lead / DefaultRate;
	}

	public string Backend => "WebAudio";

	public string Name => _shared ? "AudioWorklet, shared ring" : "AudioWorklet, posted";

	public int SampleRate { get; }

	public int BufferFrames { get; }

	/// <summary>
	/// Times the worklet has run dry since it started playing: each a gap heard, where the mix came too late to keep it fed
	/// (a stalled thread, or in a hidden tab, which the browser gives no frames, a page that posts nothing).
	/// </summary>
	public int Underruns => _disposed ? 0 : _ring?.UnderrunCount ?? AudioUnderruns();

	public void Start(IAudioRenderer renderer)
	{
		ArgumentNullException.ThrowIfNull(renderer);
		if (_renderer is not null)
			throw new InvalidOperationException("The device has already been started.");
		_renderer = renderer;
		if (_shared)
		{
			_ring = new WebAudioRing(renderer, SampleRate, BufferFrames);
			AudioRingOpen(_ring.Address, _ring.CapacityFrames);
		}
	}

	public void Pause()
	{
		_paused = true;
		_ring?.Paused = true;
		AudioPause();
	}

	public void Resume()
	{
		_paused = false;
		_ring?.Paused = false;
		AudioResume();
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		AudioClose();
		_ring?.Dispose();
	}

	/// <summary>
	/// <see cref="AudioEngine.Update"/>'s once-a-frame call. Posting samples, it tops the worklet's queue up to the lead, or,
	/// while nothing can be heard, renders the frame's worth of mix and drops it so the mix keeps time. With the shared
	/// ring, the ring's thread does both, and this does nothing.
	/// </summary>
	public void Pump(double deltaSeconds)
	{
		if (_ring is not null || _disposed || _paused || _renderer is not { } renderer)
			return;
		var wanted = AudioFramesWanted(BufferFrames);
		if (wanted < 0)
		{
			// At most a quarter second at once: a long stall (a background tab) is time the mix skips, not renders
			_owed = Math.Min(_owed + deltaSeconds * SampleRate, SampleRate / 4.0);
			var frames = (int)_owed;
			_owed -= frames;
			Render(renderer, frames, send: false);
			return;
		}
		_owed = 0;
		Render(renderer, wanted, send: true);
	}

	private void Render(IAudioRenderer renderer, int frames, bool send)
	{
		while (frames > 0)
		{
			var n = Math.Min(frames, ChunkFrames);
			var samples = _chunk.AsSpan(0, n * 2);
			renderer.Render(samples);
			if (send)
				AudioWrite(MemoryMarshal.AsBytes(samples));
			frames -= n;
		}
	}

	[JSImport("audioOpen", Module)]
	private static partial int AudioOpen(int sampleRate);

	[JSImport("audioRingSupported", Module)]
	private static partial bool AudioRingSupported();

	[JSImport("audioRingOpen", Module)]
	private static partial void AudioRingOpen(int address, int capacityFrames);

	[JSImport("audioFramesWanted", Module)]
	private static partial int AudioFramesWanted(int leadFrames);

	[JSImport("audioWrite", Module)]
	private static partial void AudioWrite([JSMarshalAs<JSType.MemoryView>] Span<byte> samples);

	[JSImport("audioUnderruns", Module)]
	private static partial int AudioUnderruns();

	[JSImport("audioPause", Module)]
	private static partial void AudioPause();

	[JSImport("audioResume", Module)]
	private static partial void AudioResume();

	[JSImport("audioClose", Module)]
	private static partial void AudioClose();
}
