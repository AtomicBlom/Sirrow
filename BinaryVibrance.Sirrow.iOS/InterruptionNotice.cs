namespace BinaryVibrance.Sirrow.iOS;

/// <summary>
/// An <c>AVAudioSessionInterruptionNotification</c>'s user info, read as the <see cref="SessionEvent"/> it means. Values
/// follow the SDK's <c>AVFAudio/AVAudioSessionTypes.h</c>.
/// </summary>
internal static class InterruptionNotice
{
	/// <summary><c>AVAudioSessionInterruptionTypeEnded</c>.</summary>
	public const nuint TypeEnded = 0;

	/// <summary><c>AVAudioSessionInterruptionTypeBegan</c>.</summary>
	public const nuint TypeBegan = 1;

	/// <summary><c>AVAudioSessionInterruptionOptionShouldResume</c>: the app may play on at once.</summary>
	public const nuint OptionShouldResume = 1;

	/// <summary>
	/// <c>AVAudioSessionInterruptionReasonAppWasSuspended</c>: the session was taken while the app was suspended, said as it
	/// runs again (iOS 14.5 to 15; iOS 16 sends no such notice).
	/// </summary>
	public const nuint ReasonAppWasSuspended = 1;

	/// <summary>
	/// The event a notice means, from its type, its options and its reason (each 0 where the notice has none), and its
	/// <c>WasSuspended</c> flag, the reason's forerunner before iOS 14.5 (false where it has none).
	/// </summary>
	public static SessionEvent Interpret(nuint type, nuint options, nuint reason, bool wasSuspended)
	{
		if (type == TypeBegan)
			return wasSuspended || reason == ReasonAppWasSuspended ? SessionEvent.WasSuspended : SessionEvent.InterruptionBegan;
		return (options & OptionShouldResume) != 0 ? SessionEvent.InterruptionEndedShouldResume : SessionEvent.InterruptionEnded;
	}
}
