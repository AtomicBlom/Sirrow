using System.Globalization;

using AVFoundation;

using BinaryVibrance.Sirrow;

using Foundation;

using ObjCRuntime;

using UIKit;

namespace HelloTone;

/// <summary>
/// The tone and what it says of itself: opens the registered output, plays 440 Hz through it, and once a second writes
/// (and shows) how many times the output has called for samples, so a log proves the output's callback runs. It also puts
/// the output through an interruption, as iOS would post one, and writes whether the output fell silent while it lasted
/// and played again after. The engine is the main thread's, which a timer updates twenty times a second.
/// </summary>
internal sealed class ToneViewController : UIViewController
{
	private const float Frequency = 440f;
	// The interruption, in the timer's ticks: begun two seconds in, ended a second later with leave to play on, and judged
	// a second after that
	private const int InterruptionBegins = 40;
	private const int InterruptionEnds = 60;
	private const int InterruptionJudged = 80;
	// Callbacks allowed while it lasts: one may be under way as it begins. A unit left running calls once a buffer
	private const long CallbacksWhileInterrupted = 2;

	// The notice's keys as AVAudioSession's framework exports them (the bindings keep their own copies internal)
	private static readonly nint AVFAudio = Dlfcn.dlopen("/System/Library/Frameworks/AVFAudio.framework/AVFAudio", 0);
	private static readonly NSString InterruptionTypeKey = Key("AVAudioSessionInterruptionTypeKey");
	private static readonly NSString InterruptionOptionKey = Key("AVAudioSessionInterruptionOptionKey");

	private readonly AudioEngine _audio;
	private UILabel? _label;
	private NSTimer? _timer; // kept for the life of the controller, which is the app's
	private int _ticks;
	private long _callbacksAsItBegan;
	private long _callbacksAsItEnded;

	public ToneViewController()
	{
		var options = new AudioOptions();
		_audio = new AudioEngine(AudioOutput.Open(options), options);
		_audio.Play(new SineTone(Frequency, 0.2f));
		Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
			$"[tone] playing {Frequency} Hz through {_audio.Device.Backend}: {_audio.Device.Name}"));
	}

	public override void ViewDidLoad()
	{
		base.ViewDidLoad();
		View!.BackgroundColor = UIColor.FromRGB(16, 24, 40);
		_label = new UILabel
		{
			TranslatesAutoresizingMaskIntoConstraints = false,
			TextColor = UIColor.White,
			Font = UIFont.MonospacedDigitSystemFontOfSize(20, UIFontWeight.Regular)!,
			Lines = 0,
			TextAlignment = UITextAlignment.Center,
		};
		View.AddSubview(_label);
		NSLayoutConstraint.ActivateConstraints(
		[
			_label.CenterXAnchor.ConstraintEqualTo(View.CenterXAnchor),
			_label.CenterYAnchor.ConstraintEqualTo(View.CenterYAnchor),
			_label.WidthAnchor.ConstraintLessThanOrEqualTo(View.WidthAnchor, 0.9f),
		]);
		_timer = NSTimer.CreateRepeatingScheduledTimer(0.05, _ => Tick());
		Show();
	}

	private void Tick()
	{
		_audio.Update();
		Interrupt(++_ticks);
		if (_ticks % 20 == 0)
			Show();
	}

	// The output's handling of interruptions, proved where nothing really interrupts it: the notices AVAudioSession posts
	// as an interruption begins and as it ends with leave to play on, posted here instead. The output should stop asking
	// for samples while it lasts and ask again after
	private void Interrupt(int tick)
	{
		switch (tick)
		{
			case InterruptionBegins:
				PostInterruption(began: true);
				_callbacksAsItBegan = _audio.Stats.Callbacks;
				break;
			case InterruptionEnds:
				_callbacksAsItEnded = _audio.Stats.Callbacks;
				PostInterruption(began: false);
				break;
			case InterruptionJudged:
				var during = _callbacksAsItEnded - _callbacksAsItBegan;
				var after = _audio.Stats.Callbacks - _callbacksAsItEnded;
				Console.WriteLine(during <= CallbacksWhileInterrupted && after > 0
					? string.Create(CultureInfo.InvariantCulture, $"[tone] interruption: silent while it lasted ({during} callbacks), playing again after ({after} in the second since)")
					: string.Create(CultureInfo.InvariantCulture, $"[tone] interruption FAILED: {during} callbacks while it lasted, {after} in the second after"));
				break;
		}
	}

	// The notice AVAudioSession posts as an interruption begins, or as one ends with its ShouldResume option
	private static void PostInterruption(bool began)
	{
		var info = began
			? NSDictionary.FromObjectsAndKeys(
				new NSObject[] { NSNumber.FromNUInt((nuint)AVAudioSessionInterruptionType.Began) },
				new NSObject[] { InterruptionTypeKey })
			: NSDictionary.FromObjectsAndKeys(
				new NSObject[] { NSNumber.FromNUInt((nuint)AVAudioSessionInterruptionType.Ended), NSNumber.FromNUInt((nuint)AVAudioSessionInterruptionOptions.ShouldResume) },
				new NSObject[] { InterruptionTypeKey, InterruptionOptionKey });
		NSNotificationCenter.DefaultCenter.PostNotificationName(AVAudioSession.InterruptionNotification.ToString(), AVAudioSession.SharedInstance(), info);
	}

	private static NSString Key(string name) =>
		Dlfcn.GetStringConstant(AVFAudio, name) ?? throw new InvalidOperationException($"AVFAudio exports no {name}.");

	private void Show()
	{
		var stats = _audio.Stats;
		var line = string.Create(CultureInfo.InvariantCulture,
			$"[tone] {_audio.Device.Backend}: the output callback has run {stats.Callbacks} times, {stats.FramesRendered} frames, the last {stats.LastCallbackFrames}, peak {stats.Peak:F2}");
		Console.WriteLine(line);
		if (_label is not null)
			_label.Text = string.Create(CultureInfo.InvariantCulture,
				$"Sirrow on iOS\n{Frequency} Hz through {_audio.Device.Backend}\n{_audio.Device.Name}\n\n{stats.Callbacks} callbacks\n{stats.FramesRendered} frames rendered");
	}
}
