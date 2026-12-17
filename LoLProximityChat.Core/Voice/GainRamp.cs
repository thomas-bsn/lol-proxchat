namespace LoLProximityChat.Core.Voice;

// Volume of one incoming voice. A jump in gain is a click: it moves towards the target by at most full scale per 50 ms.
// No Windows dependency: tested on Linux.
public sealed class GainRamp
{
    const float StepPerSample = 1f / (50 * 48); // 50 ms at 48 kHz

    float _current; // starts silent

    // Audio thread
    public void Apply(Span<float> samples, float target)
    {
        for (var i = 0; i < samples.Length; i++)
        {
            _current = _current < target ? Math.Min(_current + StepPerSample, target) : Math.Max(_current - StepPerSample, target);
            samples[i] *= _current;
        }
    }
}
