namespace LoLProximityChat.Core.Voice;

// A key or mouse button by its Windows virtual-key code (mouse: 0x04 middle, 0x05 / 0x06 side buttons), with modifiers.
// Saved as is in the settings.
public readonly record struct Hotkey(int Key, bool Ctrl = false, bool Alt = false, bool Shift = false)
{
    // Before #47 config.json kept push-to-talk as a name ("V"), and only a letter or digit was ever offered: null otherwise
    public static Hotkey? FromName(string? name) =>
        name?.Trim().ToUpperInvariant() is [var c] && (c is >= 'A' and <= 'Z' || c is >= '0' and <= '9') ? new Hotkey(c) : null;
}

// What the global hook's key presses mean (#47), as LoLProxChat's key_decision.rs keeps its decision apart from the
// hook (src-tauri/src/key_decision.rs, v0.5.26). No Windows dependency: tested on Linux. GlobalInput feeds it.
// Events fire on the hook's worker thread: TalkGate takes them as they are, the UI must post them to its thread.
public sealed class Hotkeys
{
    const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;

    readonly object _lock = new();
    readonly HashSet<int> _down = new();
    bool _talking;
    Action<Hotkey>? _capture;

    public Hotkey PushToTalk { get; set; } = new(0x56); // V (#41)
    public Hotkey Mute { get; set; } = new(0x4D, Ctrl: true); // Ctrl+M
    public Hotkey Deafen { get; set; } = new(0x44, Ctrl: true); // Ctrl+D

    public event Action<bool>? PushToTalkChanged;
    public event Action? MuteToggled;
    public event Action? DeafenToggled;

    // "Change key": the next key or button pressed, with the modifiers held, goes to captured (hook worker thread)
    // instead of doing anything. A new call replaces the pending one.
    public void CaptureNext(Action<Hotkey> captured)
    {
        lock (_lock) _capture = captured;
    }

    public void CancelCapture()
    {
        lock (_lock) _capture = null;
    }

    // Every key or button, down or up, physical only (the hook drops injected input).
    // held: the modifiers Windows says are down just before this event. A key-up the hook never saw (Win+L, UAC)
    // would otherwise leave Ctrl stuck, and typing m / d in chat would toggle mute / deafen.
    public void Input(int key, bool down, (bool Ctrl, bool Alt, bool Shift)? held = null)
    {
        key = Generic(key);
        Action<Hotkey>? captured = null;
        Hotkey pressed;
        bool? talk = null;
        bool mute = false, deafen = false;
        lock (_lock)
        {
            if (held is { } h)
            {
                Sync(VK_CONTROL, h.Ctrl);
                Sync(VK_MENU, h.Alt);
                Sync(VK_SHIFT, h.Shift);
            }
            var repeat = down && !_down.Add(key);
            if (!down) _down.Remove(key);
            pressed = new Hotkey(key, _down.Contains(VK_CONTROL), _down.Contains(VK_MENU), _down.Contains(VK_SHIFT));
            if (down && !repeat && _capture != null && key is not (VK_CONTROL or VK_MENU or VK_SHIFT))
            {
                (captured, _capture) = (_capture, null);
            }
            else if (_capture == null)
            {
                // push-to-talk: its modifiers must be held, others may be (Shift to walk...); let go of the key, it stops
                if (!_talking && down && key == PushToTalk.Key && Holds(pressed, PushToTalk)) talk = _talking = true;
                else if (_talking && !down && key == PushToTalk.Key) talk = _talking = false;
                mute = down && !repeat && pressed == Mute;
                deafen = down && !repeat && pressed == Deafen;
            }
        }
        captured?.Invoke(pressed);
        if (talk is { } t) PushToTalkChanged?.Invoke(t);
        if (mute) MuteToggled?.Invoke();
        if (deafen) DeafenToggled?.Invoke();
    }

    void Sync(int modifier, bool isDown)
    {
        if (isDown) _down.Add(modifier);
        else _down.Remove(modifier);
    }

    static bool Holds(Hotkey pressed, Hotkey wanted) =>
        (!wanted.Ctrl || pressed.Ctrl) && (!wanted.Alt || pressed.Alt) && (!wanted.Shift || pressed.Shift);

    // The low-level hook tells left from right (0xA0..0xA5): a shortcut means either
    static int Generic(int key) => key switch
    {
        0xA0 or 0xA1 => VK_SHIFT,
        0xA2 or 0xA3 => VK_CONTROL,
        0xA4 or 0xA5 => VK_MENU,
        _ => key,
    };
}
