using System.Text.Json.Serialization;

namespace LoLProximityChat.Core.Voice;

[JsonConverter(typeof(JsonStringEnumConverter<TalkMode>))] // readable in config.json
public enum TalkMode { PushToTalk, VoiceActivity }

public enum MicState { Ready, Talking, Muted } // the top bar's mic (#41): ready / you talk / muted

// When our mic goes to the room (#47), and whether we hear it (deafen). No Windows dependency: tested on Linux.
// LocalAudio feeds it the level bar's levels and sends silence while it is closed.
// Setters and events on any thread (hook thread, capture thread, UI): post the events to the UI thread.
public sealed class TalkGate(TimeProvider? time = null)
{
    public static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(300); // voice activity: a pause between words doesn't cut

    readonly TimeProvider _time = time ?? TimeProvider.System;
    readonly object _lock = new();
    TalkMode _mode;
    bool _muted, _held, _voice, _deafened;
    DateTimeOffset _lastLoud;
    MicState _state;

    public event Action<MicState>? StateChanged;
    public event Action<bool>? DeafenedChanged;

    public TalkMode Mode { get => _mode; set => Set(() => _mode = value); }

    // Voice activity threshold, on the level bar's 0..1 scale (LocalAudio.LevelChanged).
    // shortcut: the default is a guess (-36 dBFS), not measured on real mics; tune it once players try it
    public float Threshold { get; set; } = 0.4f;

    // Voice activity: how long the mic stays open after the voice drops (settings' "delay before cut")
    public TimeSpan HoldTime { get; set; } = Hold;

    public bool Muted { get => _muted; set => Set(() => _muted = value); }

    // The push-to-talk key, from Hotkeys
    public bool PushToTalkHeld { get => _held; set => Set(() => _held = value); }

    // Hear nobody (LocalAudio silences the speakers)
    public bool Deafened
    {
        get => _deafened;
        set
        {
            lock (_lock)
            {
                if (_deafened == value) return;
                _deafened = value;
            }
            DeafenedChanged?.Invoke(value);
        }
    }

    // Push-to-talk key, mute and deafen shortcuts
    public void Follow(Hotkeys keys)
    {
        keys.PushToTalkChanged += held => PushToTalkHeld = held;
        keys.MuteToggled += () => Muted = !Muted;
        keys.DeafenToggled += () => Deafened = !Deafened;
    }

    public bool Open => State == MicState.Talking;

    public MicState State
    {
        get
        {
            lock (_lock) return Compute();
        }
    }

    // Capture thread: every level of the level bar
    public void OnLevel(float level) => Set(() =>
    {
        var now = _time.GetUtcNow();
        if (level >= Threshold) _lastLoud = now;
        _voice = level >= Threshold || (_voice && now - _lastLoud < HoldTime);
    });

    MicState Compute() =>
        _muted ? MicState.Muted
        : (_mode == TalkMode.PushToTalk ? _held : _voice) ? MicState.Talking
        : MicState.Ready;

    void Set(Action change)
    {
        MicState state;
        lock (_lock)
        {
            change();
            state = Compute();
            if (state == _state) return;
            _state = state;
        }
        StateChanged?.Invoke(state);
    }
}
