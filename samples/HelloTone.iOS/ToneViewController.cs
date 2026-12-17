using System.Globalization;

using BinaryVibrance.Sirrow;

using Foundation;

using UIKit;

namespace HelloTone;

/// <summary>
/// The tone and what it says of itself: opens the registered output, plays 440 Hz through it, and once a second writes
/// (and shows) how many times the output has called for samples, so a log proves the output's callback runs. The engine
/// is the main thread's, which a timer updates twenty times a second.
/// </summary>
internal sealed class ToneViewController : UIViewController
{
	private const float Frequency = 440f;

	private readonly AudioEngine _audio;
	private UILabel? _label;
	private NSTimer? _timer; // kept for the life of the controller, which is the app's
	private int _ticks;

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
		if (++_ticks % 20 == 0)
			Show();
	}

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
