using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace BinaryVibrance.Sirrow.Web;

/// <summary>
/// The browser's output where the runtime is threaded and its memory a SharedArrayBuffer: a ring of interleaved stereo
/// samples in the runtime's own memory, which the AudioWorklet reads in place on the browser's audio thread, and a thread
/// of the device's own that mixes into it, a lead ahead of the worklet. No sample passes through the page's thread, and
/// the frame's thread does no mixing, so a long frame doesn't empty the ring.
/// </summary>
/// <remarks>
/// The two sides share a header of eight 32-bit integers, the worklet through Atomics: the frames written (this side's),
/// the frames read (the worklet's), the worklet's underruns and the frames of silence it played for them, whether the
/// output can be heard (the page's, from the AudioContext's state), and the ring's capacity in frames. Positions count
/// frames and wrap; a frame's slot is its position modulo the capacity, a power of two.
/// </remarks>
[SupportedOSPlatform("browser")]
internal sealed unsafe class WebAudioRing : IDisposable
{
	// The header's integers, as sirrow-audio.js and sirrow-audio-worklet.js read them
	private const int Written = 0, Read = 1, Underruns = 2, Audible = 4, Capacity = 5;
	private const int HeaderInts = 8;
	private const int Block = 128; // frames mixed at a time: the worklet's quantum, which divides the capacity
	private const int SleepMilliseconds = 2;

	private readonly int* _header;
	private readonly float* _samples;
	private readonly nuint _bytes;
	private readonly int _capacity;
	private readonly int _lead;
	private readonly int _rate;
	private readonly float[] _block = new float[Block * 2];
	private readonly IAudioRenderer _renderer;
	private readonly Thread _thread;
	private volatile bool _paused;
	private volatile bool _stopping;
	private bool _disposed;

	/// <summary>
	/// A ring holding at least twice <paramref name="leadFrames"/>, and its thread, started at once: in the browser a
	/// thread made while the app runs can hang its frames, so the ring is made as the app loads.
	/// </summary>
	public WebAudioRing(IAudioRenderer renderer, int sampleRate, int leadFrames)
	{
		_renderer = renderer;
		_rate = sampleRate;
		_lead = Math.Max(leadFrames, 2 * Block);
		_capacity = (int)BitOperations.RoundUpToPowerOf2((uint)(2 * _lead + Block));
		_bytes = (nuint)(HeaderInts * sizeof(int) + _capacity * 2 * sizeof(float));
		_header = (int*)NativeMemory.AlignedAlloc(_bytes, 16);
		NativeMemory.Clear(_header, _bytes);
		_samples = (float*)(_header + HeaderInts);
		_header[Capacity] = _capacity;
		_thread = new Thread(Run) { IsBackground = true, Name = "Sirrow web mix" };
#pragma warning disable CA1416 // Unsupported only by the single-threaded runtime; a ring is made only where memory is shared, so threaded
		_thread.Start();
#pragma warning restore CA1416
	}

	/// <summary>Where the header starts in the runtime's memory, which the page hands the worklet.</summary>
	public int Address => (int)_header;

	/// <summary>The ring's size in frames.</summary>
	public int CapacityFrames => _capacity;

	/// <summary>Times the worklet has run dry since it started playing.</summary>
	public int UnderrunCount => Interlocked.CompareExchange(ref _header[Underruns], 0, 0);

	/// <summary>While paused nothing is mixed: the app has left the screen, as on the other platforms.</summary>
	public bool Paused
	{
		set => _paused = value;
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		_stopping = true;
		_thread.Join();
		NativeMemory.AlignedFree(_header);
	}

	// The mix's thread: tops the ring up to the lead every couple of milliseconds while the output can be heard; while it
	// can't (no gesture yet, the worklet still loading), mixes what time has passed and drops it, so the mix keeps its time
	private void Run()
	{
		var clock = Stopwatch.StartNew();
		double last = 0, owed = 0;
		int written = 0;
		while (!_stopping)
		{
			double now = clock.Elapsed.TotalSeconds;
			double elapsed = now - last;
			last = now;
			if (_paused)
				owed = 0;
			else if (Interlocked.CompareExchange(ref _header[Audible], 0, 0) == 0)
			{
				// At most a quarter second at once: a long stall is time the mix skips, not renders
				owed = Math.Min(owed + elapsed * _rate, _rate / 4.0);
				for (; owed >= Block; owed -= Block)
					_renderer.Render(_block);
			}
			else
			{
				owed = 0;
				while (written - Interlocked.CompareExchange(ref _header[Read], 0, 0) <= _lead - Block)
				{
					_renderer.Render(_block);
					// Positions are multiples of the block, which divides the capacity, so a block never straddles the end
					int slot = written & (_capacity - 1);
					_block.AsSpan().CopyTo(new Span<float>(_samples + slot * 2, Block * 2));
					written += Block;
					Interlocked.Exchange(ref _header[Written], written);
				}
			}
			Thread.Sleep(SleepMilliseconds);
		}
	}
}
