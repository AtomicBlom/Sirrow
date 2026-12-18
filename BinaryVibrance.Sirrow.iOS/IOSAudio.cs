namespace BinaryVibrance.Sirrow.iOS;

/// <summary>The iPhone's and iPad's audio output, through a RemoteIO audio unit: what an app's iOS entry point registers.</summary>
public static class IOSAudio
{
	/// <summary>
	/// Adds the RemoteIO output to <see cref="AudioOutput"/>: the app's audio session given <paramref name="category"/> and
	/// made active, and a RemoteIO audio unit on whatever output the session plays to. It plays on as an interruption (a
	/// call, an alarm) ends where iOS says the app may, waits silent while iOS won't let it play, and is made again after
	/// a reset of the media services. Anywhere but iOS, or where the unit won't open, <see cref="AudioOutput.Open"/> goes on
	/// to the next registered output, or plays silent.
	/// </summary>
	/// <param name="category">
	/// What the app's sound is to iOS: <see cref="IOSAudioCategory.Ambient"/>, the default, for a game, whose sound
	/// goes with what it shows, as the Android and desktop outputs mark every app's; or
	/// <see cref="IOSAudioCategory.Playback"/> for an app whose sound is what it is for.
	/// </param>
	public static void Register(IOSAudioCategory category = IOSAudioCategory.Ambient) =>
		AudioOutput.Register("RemoteIO", options => (RemoteIODevice.TryOpen(options, category, out var reason), reason));
}
