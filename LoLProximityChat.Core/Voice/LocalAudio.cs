namespace LoLProximityChat.Core.Voice;

// What the audio settings do to the sound (#46), between the devices (WindowsAudio) and the room (VoiceSession).
// 48 kHz mono float. No Windows dependency: tested on Linux.
public sealed class LocalAudio
{
    const int MeterWindow = 50 * 48; // a level every 50 ms: 20 Hz
    const float MeterRangeDb = 60;   // the bar shows -60..0 dBFS

    readonly GainRamp _inputRamp = new(), _outputRamp = new(), _gateRamp = new();
    readonly JitterBuffer _monitor = new(); // the mic, played back on the speakers when Monitor is on
    float[] _monitorTemp = [];
    float _peak;
    int _measured;

    // Capture thread: 0..1 for a level bar, what the others hear (after the input gain). Post it to the UI thread.
    public event Action<float>? LevelChanged;

    // Push-to-talk / voice activity / mute, and deafen (#47)
    public TalkGate Talk { get; }

    public LocalAudio(TimeProvider? time = null) => Talk = new TalkGate(time);

    // 0..2, 1 = unchanged
    public float InputGain { get => _inputGain; set => _inputGain = Math.Clamp(value, 0, 2); }
    float _inputGain = 1;

    // 0..2, 1 = unchanged: the whole room (and the monitor)
    public float OutputVolume { get => _outputVolume; set => _outputVolume = Math.Clamp(value, 0, 2); }
    float _outputVolume = 1;

    // Hear yourself (mic test)
    public bool Monitor { get; set; }

    // Capture thread, in place: what is sent to the room
    public void ProcessMic(Span<float> samples)
    {
        _inputRamp.Apply(samples, InputGain);
        for (var i = 0; i < samples.Length; i++)
        {
            var s = samples[i] = Math.Clamp(samples[i], -1, 1); // past full scale Opus would distort
            _peak = Math.Max(_peak, Math.Abs(s));
            if (++_measured < MeterWindow) continue;
            var level = _peak <= 0 ? 0 : Math.Clamp(1 + 20 * MathF.Log10(_peak) / MeterRangeDb, 0, 1);
            Talk.OnLevel(level);
            LevelChanged?.Invoke(level);
            _peak = 0;
            _measured = 0;
        }
        if (Monitor) _monitor.Write(samples); // the mic test hears the mic, sent or not
        // closed: silence, not nothing. A sender going quiet would look late to the others' jitter buffers.
        // shortcut: voice activity opens at the next 50 ms level, so a word's first ~50 ms can be cut; look ahead with a delay line if players notice
        _gateRamp.Apply(samples, Talk.Open ? 1 : 0);
    }

    // Playback thread, in place: the room's mix, as played
    public void ProcessSpeakers(Span<float> mix)
    {
        if (Monitor)
        {
            if (_monitorTemp.Length < mix.Length) _monitorTemp = new float[mix.Length];
            var mic = _monitorTemp.AsSpan(0, mix.Length);
            _monitor.Read(mic);
            for (var i = 0; i < mix.Length; i++) mix[i] += mic[i];
        }
        _outputRamp.Apply(mix, Talk.Deafened ? 0 : OutputVolume);
        for (var i = 0; i < mix.Length; i++) mix[i] = Math.Clamp(mix[i], -1, 1);
    }
}
