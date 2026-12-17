using System.Runtime.InteropServices;

namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// The app's <c>AVAudioSession</c>, through the Objective-C runtime: what iOS is told the app's sound is (its category),
/// the rate and buffer the app would like, and the switch that makes it the app's turn to play. iOS gives the session its
/// own rate and buffer, which are read back once it is active. Also where the session's interruptions (a call, an alarm,
/// another app taking the output) are heard.
/// </summary>
internal static unsafe class AudioSession
{
	// AVAudioSession's framework since iOS 14.5; AVFoundation re-exports it
	private const string Framework = "/System/Library/Frameworks/AVFAudio.framework/AVFAudio";

	private const nuint InterruptionTypeBegan = 1; // AVAudioSessionInterruptionTypeBegan; Ended is 0

	private static readonly nint Library = NativeLibrary.Load(Framework);
	private static readonly nint Session = ObjC.Send(ObjC.Class("AVAudioSession"), ObjC.Selector("sharedInstance"));

	private static readonly nint CategoryPlayback = ObjC.Constant(Library, "AVAudioSessionCategoryPlayback");
	private static readonly nint CategoryAmbient = ObjC.Constant(Library, "AVAudioSessionCategoryAmbient");
	private static readonly nint InterruptionNotification = ObjC.Constant(Library, "AVAudioSessionInterruptionNotification");
	private static readonly nint InterruptionTypeKey = ObjC.Constant(Library, "AVAudioSessionInterruptionTypeKey");

	private static readonly nint SelSetCategory = ObjC.Selector("setCategory:error:");
	private static readonly nint SelSetPreferredSampleRate = ObjC.Selector("setPreferredSampleRate:error:");
	private static readonly nint SelSetPreferredIOBufferDuration = ObjC.Selector("setPreferredIOBufferDuration:error:");
	private static readonly nint SelSetActive = ObjC.Selector("setActive:error:");
	private static readonly nint SelSampleRate = ObjC.Selector("sampleRate");
	private static readonly nint SelIOBufferDuration = ObjC.Selector("IOBufferDuration");
	private static readonly nint SelCurrentRoute = ObjC.Selector("currentRoute");
	private static readonly nint SelOutputs = ObjC.Selector("outputs");
	private static readonly nint SelFirstObject = ObjC.Selector("firstObject");
	private static readonly nint SelPortName = ObjC.Selector("portName");
	private static readonly nint SelDefaultCenter = ObjC.Selector("defaultCenter");
	private static readonly nint SelAddObserver = ObjC.Selector("addObserverForName:object:queue:usingBlock:");
	private static readonly nint SelRetain = ObjC.Selector("retain");
	private static readonly nint SelUserInfo = ObjC.Selector("userInfo");
	private static readonly nint SelObjectForKey = ObjC.Selector("objectForKey:");
	private static readonly nint SelUnsignedIntegerValue = ObjC.Selector("unsignedIntegerValue");

	private static Action<bool>? s_interrupted;
	private static nint s_observer;

	/// <summary>
	/// Gives the session <paramref name="category"/>, asks for <paramref name="sampleRate"/> (0: the output's own) and a
	/// buffer of <paramref name="bufferSeconds"/>, and makes it active; "" on success, else why not. The rate and buffer
	/// are preferences iOS may decline: <see cref="SampleRate"/> and <see cref="IOBufferDuration"/> say what it chose.
	/// </summary>
	public static string Activate(IOSAudioCategory category, int sampleRate, double bufferSeconds)
	{
		var (value, name) = category switch
		{
			IOSAudioCategory.Playback => (CategoryPlayback, "Playback"),
			IOSAudioCategory.Ambient => (CategoryAmbient, "Ambient"),
			_ => throw new ArgumentOutOfRangeException(nameof(category), category, "Not an audio session category."),
		};
		var failure = ObjC.SendWithError(Session, SelSetCategory, value);
		if (failure.Length != 0)
			return $"the audio session would not take the {name} category: {failure}";
		// Preferences only: a rate or buffer iOS declines leaves the one it has, read back below
		if (sampleRate > 0)
			ObjC.SendWithError(Session, SelSetPreferredSampleRate, (double)sampleRate);
		ObjC.SendWithError(Session, SelSetPreferredIOBufferDuration, bufferSeconds);
		return Reactivate();
	}

	/// <summary>Makes the session active again, after an interruption or a <see cref="Deactivate"/>; "" or why not.</summary>
	public static string Reactivate()
	{
		var failure = ObjC.SendWithError(Session, SelSetActive, true);
		return failure.Length == 0 ? "" : $"the audio session would not become active: {failure}";
	}

	/// <summary>Gives the output back to the rest of the system: other apps' audio may resume.</summary>
	public static void Deactivate() => ObjC.SendWithError(Session, SelSetActive, false);

	/// <summary>The output's rate as the active session runs it, in frames per second.</summary>
	public static double SampleRate => ObjC.SendDouble(Session, SelSampleRate);

	/// <summary>The output's buffer as the active session runs it, in seconds.</summary>
	public static double IOBufferDuration => ObjC.SendDouble(Session, SelIOBufferDuration);

	/// <summary>The name of the output the session plays to now, as iOS gives it ("Speaker", a headphone's name).</summary>
	public static string OutputName
	{
		get
		{
			var outputs = ObjC.Send(ObjC.Send(Session, SelCurrentRoute), SelOutputs);
			var first = outputs == 0 ? 0 : ObjC.Send(outputs, SelFirstObject);
			return (first == 0 ? null : ObjC.ToManaged(ObjC.Send(first, SelPortName))) ?? "no output";
		}
	}

	/// <summary>
	/// Calls <paramref name="interrupted"/> as an interruption of the session begins (true: iOS has stopped the app's
	/// output) and ends (false: the app may play again), on the thread iOS posts it from; null stops calling anything.
	/// </summary>
	public static void Observe(Action<bool>? interrupted)
	{
		Volatile.Write(ref s_interrupted, interrupted);
		if (interrupted is null || s_observer != 0)
			return;
		var block = ObjCBlock.Global((nint)(delegate* unmanaged<nint, nint, void>)&OnInterruption, "v16@?0@8");
		var center = ObjC.Send(ObjC.Class("NSNotificationCenter"), SelDefaultCenter);
		var observer = ((delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint>)ObjC.MsgSend)(
			center, SelAddObserver, InterruptionNotification, Session, 0, block);
		// Kept for the life of the process, as the block is: the session is the process's
		s_observer = ObjC.Send(observer, SelRetain);
	}

	// The notification centre's block: an AVAudioSessionInterruptionNotification
	[UnmanagedCallersOnly]
	private static void OnInterruption(nint block, nint notification)
	{
		var type = ObjC.Send(ObjC.Send(notification, SelUserInfo), SelObjectForKey, InterruptionTypeKey);
		var began = type != 0 && ObjC.SendUInt(type, SelUnsignedIntegerValue) == InterruptionTypeBegan;
		Volatile.Read(ref s_interrupted)?.Invoke(began);
	}
}
