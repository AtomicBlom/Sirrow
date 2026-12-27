namespace BinaryVibrance.Sirrow.Dsp;

/// <summary>The shape of an <see cref="Envelope"/>: how a note rises, falls to where it holds, and dies away once let go.</summary>
/// <param name="Attack">Seconds from silence to full.</param>
/// <param name="Decay">Seconds for the fall toward <paramref name="Sustain"/> to cover 60 dB.</param>
/// <param name="Sustain">The level held while the note is held, 0 to 1.</param>
/// <param name="Release">Seconds for the fall to silence after the note is let go to cover 60 dB.</param>
public readonly record struct EnvelopeShape(float Attack, float Decay, float Sustain, float Release)
{
	/// <summary>
	/// Seconds for the level held to fall 60 dB while the note is still held, as an FM chip's second decay does: 0 (the
	/// default) holds at <see cref="Sustain"/> for as long as the note is.
	/// </summary>
	public float Fall { get; init; }

	/// <summary>
	/// Whether the decay falls at a steady rate in decibels until it reaches <see cref="Sustain"/>, as an FM chip's does, then
	/// holds there or falls on by <see cref="Fall"/>. By default it eases toward the sustain, fast at first and slower as it
	/// nears it, and a <see cref="Fall"/> lowers the level it eases toward.
	/// </summary>
	public bool Steady { get; init; }

	/// <summary>
	/// Seconds of silence between the note's start and the attack: 0 (the default) starts at once. A note let go while it
	/// waits still sounds if it is struck, with no <see cref="Sustain"/> to hold; one that would have been held doesn't.
	/// </summary>
	public float Delay { get; init; }

	/// <summary>
	/// An attack, decay, sustain and release, as given, falling while held, decaying steadily and starting late if asked to.
	/// </summary>
	public static EnvelopeShape Adsr(float attack, float decay, float sustain, float release, float fall = 0f, bool steady = false, float delay = 0f) =>
		new(attack, decay, sustain, release) { Fall = fall, Steady = steady, Delay = delay };

	/// <summary>
	/// A struck sound: at once to full, then dying away over <paramref name="seconds"/> whether held or not. (Named for
	/// what it sounds like, since <see cref="Decay"/> is the shape's own decay time.)
	/// </summary>
	public static EnvelopeShape Struck(float seconds) => new(0.0005f, seconds, 0f, seconds);

	/// <summary>On and off, with only enough of a ramp either way not to click.</summary>
	public static EnvelopeShape Gate => new(0.005f, 0f, 1f, 0.02f);
}
