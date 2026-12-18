namespace BinaryVibrance.Sirrow.iOS;

/// <summary>What the app's audio session tells the output, as <see cref="RemoteIOLifecycle"/> acts on it.</summary>
internal enum SessionEvent
{
	/// <summary>An interruption began (a call, an alarm, another app's audio that doesn't mix): iOS has taken the output.</summary>
	InterruptionBegan,

	/// <summary>An interruption ended, and iOS says the app may play on at once (the ShouldResume option).</summary>
	InterruptionEndedShouldResume,

	/// <summary>
	/// An interruption ended without ShouldResume: the user turned to something else (another app's music), so the output
	/// waits to be brought back, by the app becoming active or resuming, rather than take the output back itself.
	/// </summary>
	InterruptionEnded,

	/// <summary>
	/// iOS took the session while the app was suspended, and says so only as the app runs again. No interruption is in
	/// progress and none will end, so the output starts again if it should be playing.
	/// </summary>
	WasSuspended,

	/// <summary>The app became active (<c>UIApplicationDidBecomeActiveNotification</c>): an output still waiting tries to start.</summary>
	BecameActive,

	/// <summary>The media services restarted: every audio unit is dead, and the session's settings are gone.</summary>
	MediaServicesReset,

	/// <summary>The output's route changed (headphones, Bluetooth): its name and buffer may have changed with it.</summary>
	RouteChanged,
}
