namespace LoLProximityChat.Core.Voice;

// Decoded voice of one peer (48 kHz mono) waiting to be played. No Windows dependency: tested on Linux.
// Network packets arrive in bursts: playback starts once TargetMs is buffered, so a late packet doesn't cut the voice.
public sealed class JitterBuffer
{
    const int SamplesPerMs = 48;
    public const int MinTargetMs = 40, MaxTargetMs = 120, StepMs = 20;
    const int SlackMs = 60; // above TargetMs + SlackMs the oldest voice is dropped: the lag stays bounded (#42 got stuck at 500 ms)
    const int SteadySamples = 10_000 * SamplesPerMs; // played without running dry for that long: try a smaller target

    readonly Queue<float> _samples = new();
    readonly object _lock = new();
    bool _playing;
    int _steady; // samples played since the last time we ran dry or lowered the target

    public int TargetMs { get; private set; } = MinTargetMs;

    public double BufferedMs { get { lock (_lock) return (double)_samples.Count / SamplesPerMs; } }

    // Network thread
    public void Write(ReadOnlySpan<float> samples)
    {
        lock (_lock)
        {
            foreach (var s in samples) _samples.Enqueue(s);
            if (_samples.Count > (TargetMs + SlackMs) * SamplesPerMs)
                while (_samples.Count > TargetMs * SamplesPerMs) _samples.Dequeue();
        }
    }

    // Audio thread: always fills the whole output, silence when there is nothing to play
    public void Read(Span<float> output)
    {
        lock (_lock)
        {
            if (!_playing && _samples.Count >= TargetMs * SamplesPerMs) _playing = true;
            var i = 0;
            if (_playing)
                for (; i < output.Length && _samples.Count > 0; i++) output[i] = _samples.Dequeue();
            output[i..].Clear();
            if (_playing && i < output.Length)
            {
                // ran dry: the network is later than we thought, keep more in reserve.
                // shortcut: a sender that stops sending (push-to-talk, #47) also counts as late; have it send silence or ignore long gaps then
                _playing = false;
                TargetMs = Math.Min(TargetMs + StepMs, MaxTargetMs);
                _steady = 0;
            }
            else if (_playing && (_steady += i) >= SteadySamples)
            {
                TargetMs = Math.Max(TargetMs - StepMs, MinTargetMs);
                _steady = 0;
            }
        }
    }
}
