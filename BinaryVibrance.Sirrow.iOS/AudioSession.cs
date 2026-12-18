using System.Runtime.InteropServices;

namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// The app's <c>AVAudioSession</c>, through the Objective-C runtime: what iOS is told the app's sound is (its category),
/// the rate and buffer the app would like, and the switch that makes it the app's turn to play. iOS gives the session its
/// own rate and buffer, which are read back once it is active. Also where the session's events are heard: interruptions
/// (a call, an alarm, another app taking the output), a reset of the media services, a change of route, and the app
/// becoming active. Each output joins (<see cref="Join"/>) to hear them, and the session is given back as the last one leaves.
/// </summary>
internal static unsafe class AudioSession
{
	// AVAudioSession's framework since iOS 14.5; AVFoundation re-exports it
	internal const string Framework = "/System/Library/Frameworks/AVFAudio.framework/AVFAudio";
	private const string UIKitFramework = "/System/Library/Frameworks/UIKit.framework/UIKit";
	private const nuint NotifyOthersOnDeactivation = 1; // AVAudioSessionSetActiveOptionNotifyOthersOnDeactivation
	private const string BlockTakingObject = "v16@?0@8";  // a block's type encoding: returns void, takes one object

	private static readonly nint Library = NativeLibrary.Load(Framework);
	private static readonly nint Session = ObjC.Send(ObjC.Class("AVAudioSession"), ObjC.Selector("sharedInstance"));

	private static readonly nint CategoryPlayback = ObjC.Constant(Library, "AVAudioSessionCategoryPlayback");
	private static readonly nint CategoryAmbient = ObjC.Constant(Library, "AVAudioSessionCategoryAmbient");
	private static readonly nint InterruptionNotification = ObjC.Constant(Library, "AVAudioSessionInterruptionNotification");
	private static readonly nint InterruptionTypeKey = ObjC.Constant(Library, "AVAudioSessionInterruptionTypeKey");
	private static readonly nint InterruptionOptionKey = ObjC.Constant(Library, "AVAudioSessionInterruptionOptionKey");
	private static readonly nint InterruptionReasonKey = ObjC.TryConstant(Library, "AVAudioSessionInterruptionReasonKey");
	private static readonly nint InterruptionWasSuspendedKey = ObjC.TryConstant(Library, "AVAudioSessionInterruptionWasSuspendedKey");
	private static readonly nint MediaServicesWereResetNotification = ObjC.Constant(Library, "AVAudioSessionMediaServicesWereResetNotification");
	private static readonly nint RouteChangeNotification = ObjC.Constant(Library, "AVAudioSessionRouteChangeNotification");
	private static readonly nint DidBecomeActiveNotification = UIKitConstant("UIApplicationDidBecomeActiveNotification");

	private static readonly nint SelSetCategory = ObjC.Selector("setCategory:error:");
	private static readonly nint SelCategory = ObjC.Selector("category");
	private static readonly nint SelSetPreferredSampleRate = ObjC.Selector("setPreferredSampleRate:error:");
	private static readonly nint SelSetPreferredIOBufferDuration = ObjC.Selector("setPreferredIOBufferDuration:error:");
	private static readonly nint SelSetActive = ObjC.Selector("setActive:error:");
	private static readonly nint SelSetActiveWithOptions = ObjC.Selector("setActive:withOptions:error:");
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

	private static readonly SessionClients Clients = new();
	private static readonly Lock Gate = new(); // the configuration and the observers', never taken on the audio thread
	private static (IOSAudioCategory Category, int SampleRate, double BufferSeconds)? s_configuration;
	private static bool s_observing;

	/// <summary>
	/// Gives the session <paramref name="category"/>, and asks for <paramref name="sampleRate"/> (0: the output's own) and
	/// a buffer of <paramref name="bufferSeconds"/>; "" on success, else why not. The rate and buffer are preferences iOS
	/// may decline: <see cref="SampleRate"/> and <see cref="IOBufferDuration"/> say what it chose once the session is
	/// active. Kept, so the session is set the same way again after a reset of the media services.
	/// </summary>
	public static string Configure(IOSAudioCategory category, int sampleRate, double bufferSeconds)
	{
		lock (Gate)
		{
			var failure = Apply(category, sampleRate, bufferSeconds);
			if (failure.Length == 0)
				s_configuration = (category, sampleRate, bufferSeconds);
			return failure;
		}
	}

	/// <summary>
	/// Makes the session active; "" on success, else why not. iOS refuses while a call holds the output, and refuses a
	/// session that doesn't mix (<see cref="IOSAudioCategory.Playback"/>) while the app is in the background.
	/// </summary>
	public static string Activate()
	{
		var failure = ObjC.SendWithError(Session, SelSetActive, true);
		return failure.Length == 0 ? "" : $"the audio session would not become active: {failure}";
	}

	/// <summary>The output's rate as the session runs it, in frames per second.</summary>
	public static double SampleRate => ObjC.SendDouble(Session, SelSampleRate);

	/// <summary>The output's buffer as the session runs it, in seconds.</summary>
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
	/// Adds an output, which holds the session and hears its events, on the thread iOS posts each from, until it leaves.
	/// </summary>
	public static void Join(Action<SessionEvent> listener)
	{
		lock (Gate)
		{
			Observe();
			Clients.Join(listener);
		}
	}

	/// <summary>
	/// Takes an output away. The last to leave gives the session back, telling the apps it interrupted that they may play
	/// again.
	/// </summary>
	public static void Leave(Action<SessionEvent> listener)
	{
		lock (Gate)
		{
			if (Clients.Leave(listener))
				ObjC.SendWithError(Session, SelSetActiveWithOptions, false, NotifyOthersOnDeactivation);
		}
	}

	/// <summary>Reports what happened to the output or its session on the standard error, each line starting <c>[Sirrow]</c>.</summary>
	public static void Log(string message) => Console.Error.WriteLine($"[Sirrow] {message}");

	private static string Apply(IOSAudioCategory category, int sampleRate, double bufferSeconds)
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
		// Read back from iOS, so the log shows what the session took rather than what was asked
		Log($"the audio session's category is {ObjC.ToManaged(ObjC.Send(Session, SelCategory)) ?? name}");
		// Preferences only: a rate or buffer iOS declines leaves the one it has
		if (sampleRate > 0)
			ObjC.SendWithError(Session, SelSetPreferredSampleRate, (double)sampleRate);
		ObjC.SendWithError(Session, SelSetPreferredIOBufferDuration, bufferSeconds);
		return "";
	}

	// The session's observers, registered once for the process, as the blocks and observers live as long as it does.
	// Under Gate
	private static void Observe()
	{
		if (s_observing)
			return;
		s_observing = true;
		var center = ObjC.Send(ObjC.Class("NSNotificationCenter"), SelDefaultCenter);
		AddObserver(center, InterruptionNotification, Session, &OnInterruption);
		AddObserver(center, MediaServicesWereResetNotification, Session, &OnMediaServicesReset);
		AddObserver(center, RouteChangeNotification, Session, &OnRouteChange);
		if (DidBecomeActiveNotification != 0)
			AddObserver(center, DidBecomeActiveNotification, 0, &OnDidBecomeActive);
	}

	// Has `handler` called, on the posting thread, for each notification `name` from `sender` (0: from anyone)
	private static void AddObserver(nint center, nint name, nint sender, delegate* unmanaged<nint, nint, void> handler)
	{
		var block = ObjCBlock.Global((nint)handler, BlockTakingObject);
		var observer = ((delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint>)ObjC.MsgSend)(
			center, SelAddObserver, name, sender, 0, block);
		ObjC.Send(observer, SelRetain);
	}

	// A UIKit notification's name, or 0 where UIKit isn't there to post it
	private static nint UIKitConstant(string name)
	{
		if (NativeLibrary.TryLoad(UIKitFramework, out var uikit))
		{
			var value = ObjC.TryConstant(uikit, name);
			if (value != 0)
				return value;
		}
		return ObjC.TryConstant(NativeLibrary.GetMainProgramHandle(), name); // Mac Catalyst's UIKit lies elsewhere
	}

	private static void Raise(SessionEvent sessionEvent) =>
		Clients.Raise(sessionEvent, ex => Log($"an output failed on the audio session's {sessionEvent}: {ex}"));

	// An NSNumber of the notification's user info as an NSUInteger: 0 where the key, or its value, is missing
	private static nuint UnsignedValue(nint userInfo, nint key)
	{
		if (userInfo == 0 || key == 0)
			return 0;
		var number = ObjC.Send(userInfo, SelObjectForKey, key);
		return number == 0 ? 0 : ObjC.SendUInt(number, SelUnsignedIntegerValue);
	}

	// Each notification's block. The thread is iOS's, where an exception would end the app, so none leaves

	[UnmanagedCallersOnly]
	private static void OnInterruption(nint block, nint notification)
	{
		try
		{
			var info = ObjC.Send(notification, SelUserInfo);
			Raise(InterruptionNotice.Interpret(
				UnsignedValue(info, InterruptionTypeKey),
				UnsignedValue(info, InterruptionOptionKey),
				UnsignedValue(info, InterruptionReasonKey),
				UnsignedValue(info, InterruptionWasSuspendedKey) != 0));
		}
		catch (Exception ex)
		{
			Log($"the audio session's interruption could not be handled: {ex}");
		}
	}

	[UnmanagedCallersOnly]
	private static void OnMediaServicesReset(nint block, nint notification)
	{
		try
		{
			// The session's settings went with the media services: set them again before the outputs make their units again
			lock (Gate)
			{
				if (s_configuration is { } configuration
					&& Apply(configuration.Category, configuration.SampleRate, configuration.BufferSeconds) is { Length: > 0 } failure)
					Log($"the media services were reset, and the audio session would not be set up again: {failure}");
			}
			Raise(SessionEvent.MediaServicesReset);
		}
		catch (Exception ex)
		{
			Log($"the reset of the media services could not be handled: {ex}");
		}
	}

	[UnmanagedCallersOnly]
	private static void OnRouteChange(nint block, nint notification)
	{
		try
		{
			Raise(SessionEvent.RouteChanged);
		}
		catch (Exception ex)
		{
			Log($"the audio route's change could not be handled: {ex}");
		}
	}

	[UnmanagedCallersOnly]
	private static void OnDidBecomeActive(nint block, nint notification)
	{
		try
		{
			Raise(SessionEvent.BecameActive);
		}
		catch (Exception ex)
		{
			Log($"the app becoming active could not be handled: {ex}");
		}
	}
}
