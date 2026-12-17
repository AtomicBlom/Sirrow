using BinaryVibrance.Sirrow;

namespace HelloTone;

/// <summary>A sine tone at <c>frequency</c> Hz, the same in both ears, playing until it is stopped.</summary>
internal sealed class SineTone(float frequency, float amplitude) : AudioSource
{
	private double _phase;
	private double _step;

	protected override void OnStart(int sampleRate) => _step = frequency / (double)sampleRate;

	protected override bool Render(Span<float> left, Span<float> right, in AudioRenderInfo info)
	{
		for (var i = 0; i < info.Frames; i++)
		{
			var sample = amplitude * MathF.Sin((float)(_phase * 2.0 * Math.PI));
			left[i] = sample;
			right[i] = sample;
			_phase += _step;
			if (_phase >= 1.0)
				_phase -= 1.0;
		}
		return true;
	}
}
