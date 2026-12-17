namespace BinaryVibrance.Sirrow.iOS;

/// <summary>What the app's sound is to iOS: the audio session category <see cref="IOSAudio.Register"/> sets.</summary>
public enum IOSAudioCategory
{
	/// <summary>
	/// The app's sound is what it is for (a music app, a studio): it plays with the Ring/Silent switch at silent, and
	/// stops other apps' audio as it starts. <c>AVAudioSessionCategoryPlayback</c>.
	/// </summary>
	Playback,

	/// <summary>
	/// The app's sound goes with what it shows (most games): the Ring/Silent switch silences it, and other apps' audio plays
	/// on beneath it. <c>AVAudioSessionCategoryAmbient</c>.
	/// </summary>
	Ambient,
}
