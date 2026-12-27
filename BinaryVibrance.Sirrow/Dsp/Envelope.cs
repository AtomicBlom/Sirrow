using System.Runtime.CompilerServices;

namespace BinaryVibrance.Sirrow.Dsp;

/// <summary>
/// A note's level over time, by an <see cref="EnvelopeShape"/>: a straight attack, then exponential decay and release,
/// so each falls by 60 dB over its time. The decay eases toward the sustain, or with <see cref="EnvelopeShape.Steady"/>
/// falls at a steady rate in decibels until it reaches it; a <see cref="EnvelopeShape.Fall"/> carries on down while the
/// note is held, and a <see cref="EnvelopeShape.Delay"/> holds the attack back. Gate it on and off; read it once a sample.
/// </summary>
public struct Envelope
{
	// Wait: gated on, the attack still held back by the delay. Hold: a steady decay has reached its sustain, and stays there or
	// falls on by the fall
	private enum Stage : byte { Idle, Wait, Attack, Decay, Hold, Release }

	// Where a release, or a decay with nothing to sustain, is taken as over: 80 dB down
	private const float IdleLevel = 1e-4f;

	private Stage _stage;
	private float _level;
	private float _attackStep, _decayFactor, _releaseFactor, _sustain, _fallFactor;
	private bool _steady;
	private int _delayFrames, _waitFrames;

	// What an easing decay heads for: the sustain, lowered by the fall as it goes
	private float _target;

	/// <summary>Works out the per-sample steps of <paramref name="shape"/> at <paramref name="rate"/>. Call before gating it.</summary>
	public void Prepare(in EnvelopeShape shape, int rate)
	{
		_attackStep = 1f / (MathF.Max(shape.Attack, 0.0005f) * rate);
		_decayFactor = MathF.Exp(-6.9078f / (MathF.Max(shape.Decay, 0.0005f) * rate));
		_releaseFactor = MathF.Exp(-6.9078f / (MathF.Max(shape.Release, 0.0005f) * rate));
		_fallFactor = shape.Fall > 0f ? MathF.Exp(-6.9078f / (shape.Fall * rate)) : 1f;
		_sustain = Math.Clamp(shape.Sustain, 0f, 1f);
		_steady = shape.Steady;
		_target = _sustain;
		_delayFrames = (int)MathF.Round(MathF.Max(shape.Delay, 0f) * rate);
	}

	/// <summary>The level now, 0 to 1.</summary>
	public readonly float Level => _level;

	/// <summary>Whether it has died away and gives silence until gated on again.</summary>
	public readonly bool IsIdle => _stage == Stage.Idle;

	/// <summary>Whether it is gated on with its attack still to come, held back by its delay: quiet, and not over.</summary>
	public readonly bool IsWaiting => _stage == Stage.Wait;

	/// <summary>
	/// On starts the attack from the level now, so a note struck again doesn't click; off starts the release from it. With a
	/// delay, on waits first, whatever was sounding dying away as it does; off then calls the attack off, but not a struck
	/// sound's, which has no sustain to be held at and plays whether held or not.
	/// </summary>
	public void Gate(bool on)
	{
		if (on)
		{
			_waitFrames = _delayFrames;
			_stage = _waitFrames > 0 ? Stage.Wait : Stage.Attack;
		}
		else if (_stage != Stage.Wait || _sustain > 0f)
			_stage = _level > 0f ? Stage.Release : Stage.Idle;
	}

	/// <summary>The next sample's level.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public float Next()
	{
		switch (_stage)
		{
			case Stage.Wait:
				WaitStep();
				break;
			case Stage.Attack:
				_level += _attackStep;
				if (_level >= 1f)
				{
					_level = 1f;
					_stage = Stage.Decay;
					_target = _sustain;
				}
				break;
			case Stage.Decay when _steady:
				_level = SteadyStep(_level * _decayFactor, _sustain, ref _stage);
				break;
			case Stage.Decay:
				_target *= _fallFactor;
				_level = _target + (_level - _target) * _decayFactor;
				// With nothing left to ease toward, it is done once it has fallen as far as a release does: left alone it
				// would sink into the denormal range, where a float is many times slower, and never reach zero
				if (Ends(_target, _fallFactor) && _level < IdleLevel)
				{
					_level = 0f;
					_stage = Stage.Idle;
				}
				break;
			case Stage.Hold:
			case Stage.Release:
				_level *= _stage == Stage.Hold ? _fallFactor : _releaseFactor;
				if (_level < IdleLevel)
				{
					_level = 0f;
					_stage = Stage.Idle;
				}
				break;
			default:
				_level = 0f;
				break;
		}
		return _level;
	}

	/// <summary>
	/// The next <c>levels.Length</c> samples' levels, the same as as many <see cref="Next"/> calls, a stage at a time: for a
	/// voice that renders a block per operator rather than a sample.
	/// </summary>
	public void Fill(Span<float> levels)
	{
		var i = 0;
		var n = levels.Length;
		while (i < n)
		{
			switch (_stage)
			{
				case Stage.Wait:
					while (i < n && _stage == Stage.Wait)
					{
						WaitStep();
						levels[i++] = _level;
					}
					break;
				case Stage.Attack:
					while (i < n)
					{
						_level += _attackStep;
						if (_level >= 1f)
						{
							_level = 1f;
							_stage = Stage.Decay;
							_target = _sustain;
							levels[i++] = 1f;
							break;
						}
						levels[i++] = _level;
					}
					break;
				case Stage.Decay when _steady:
					{
						var level = _level;
						var stage = Stage.Decay;
						while (i < n && stage == Stage.Decay)
							levels[i++] = level = SteadyStep(level * _decayFactor, _sustain, ref stage);
						_level = level;
						_stage = stage;
					}
					break;
				case Stage.Decay:
					{
						var level = _level;
						var target = _target;
						var fall = _fallFactor;
						var factor = _decayFactor;
						for (; i < n; i++)
						{
							target *= fall;
							level = target + (level - target) * factor;
							if (Ends(target, fall) && level < IdleLevel)
							{
								level = 0f;
								_stage = Stage.Idle;
								levels[i++] = 0f;
								break;
							}
							levels[i] = level;
						}
						_level = level;
						_target = target;
					}
					break;
				case Stage.Hold:
				case Stage.Release:
					{
						var factor = _stage == Stage.Hold ? _fallFactor : _releaseFactor;
						while (i < n)
						{
							_level *= factor;
							if (_level < IdleLevel)
							{
								_level = 0f;
								_stage = Stage.Idle;
								levels[i++] = 0f;
								break;
							}
							levels[i++] = _level;
						}
					}
					break;
				default:
					_level = 0f;
					levels[i..].Clear();
					i = n;
					break;
			}
		}
	}

	// A sample of the wait: what was sounding dies away by the release, and the attack comes next once the delay is up
	private void WaitStep()
	{
		_level *= _releaseFactor;
		if (_level < IdleLevel)
			_level = 0f;
		if (--_waitFrames <= 0)
			_stage = Stage.Attack;
	}

	// A steady decay's next level: at the sustain once it gets there, to hold (or fall on), or done at the idle level with no
	// sustain to reach
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static float SteadyStep(float level, float sustain, ref Stage stage)
	{
		if (sustain > 0f)
		{
			if (level > sustain)
				return level;
			stage = Stage.Hold;
			return sustain;
		}
		if (level >= IdleLevel)
			return level;
		stage = Stage.Idle;
		return 0f;
	}

	// Whether an easing decay has nothing left to ease toward: no sustain, or one the fall has taken down to the idle level
	private static bool Ends(float target, float fall) => target <= 0f || (fall < 1f && target < IdleLevel);
}
