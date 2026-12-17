using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.Tests;

// What the global keyboard and mouse hook means (#47): push-to-talk, mute and deafen shortcuts, "change key"
public class HotkeysTests
{
    const int V = 0x56, M = 0x4D, D = 0x44, LCtrl = 0xA2, LShift = 0xA0, XButton1 = 0x05;

    [Fact]
    public void Push_to_talk_is_V_held_by_default_and_key_repeats_say_nothing()
    {
        var keys = new Hotkeys();
        var held = new List<bool>();
        keys.PushToTalkChanged += held.Add;

        keys.Input(V, true);
        keys.Input(V, true); // Windows repeats a held key
        keys.Input(V, false);

        Assert.Equal([true, false], held);
    }

    [Fact]
    public void Push_to_talk_works_with_a_modifier_held_and_is_released_even_if_the_modifier_was_let_go_first()
    {
        var keys = new Hotkeys();
        var held = new List<bool>();
        keys.PushToTalkChanged += held.Add;

        keys.Input(LShift, true); // walking with Shift, say
        keys.Input(V, true);
        keys.Input(LShift, false);
        keys.Input(V, false);

        Assert.Equal([true, false], held);
    }

    [Fact]
    public void Ctrl_M_toggles_mute_and_Ctrl_D_deafen_but_M_or_D_alone_do_nothing()
    {
        var keys = new Hotkeys();
        int mute = 0, deafen = 0;
        keys.MuteToggled += () => mute++;
        keys.DeafenToggled += () => deafen++;

        keys.Input(M, true); keys.Input(M, false);
        keys.Input(LCtrl, true);
        keys.Input(M, true); keys.Input(M, true); keys.Input(M, false);
        keys.Input(D, true); keys.Input(D, false);
        keys.Input(LCtrl, false);

        Assert.Equal((1, 1), (mute, deafen));
    }

    [Fact]
    public void A_mouse_side_button_can_be_the_push_to_talk()
    {
        var keys = new Hotkeys { PushToTalk = new Hotkey(XButton1) };
        var held = new List<bool>();
        keys.PushToTalkChanged += held.Add;

        keys.Input(V, true);
        keys.Input(XButton1, true);
        keys.Input(XButton1, false);

        Assert.Equal([true, false], held);
    }

    [Fact]
    public void Change_key_takes_the_next_key_with_its_modifiers_and_triggers_nothing_meanwhile()
    {
        var keys = new Hotkeys();
        Hotkey? captured = null;
        var mute = 0;
        keys.MuteToggled += () => mute++;

        keys.CaptureNext(k => captured = k);
        keys.Input(LCtrl, true);
        Assert.Null(captured); // a modifier alone is not a key
        keys.Input(M, true);
        keys.Input(M, false);
        keys.Input(LCtrl, false);

        Assert.Equal(new Hotkey(M, Ctrl: true), captured);
        Assert.Equal(0, mute);
    }

    [Fact]
    public void A_lost_Ctrl_key_up_does_not_leave_Ctrl_stuck_when_the_hook_gives_the_real_modifier_state()
    {
        var keys = new Hotkeys();
        var mute = 0;
        keys.MuteToggled += () => mute++;
        var none = (Ctrl: false, Alt: false, Shift: false);

        keys.Input(LCtrl, true, none); // Ctrl down (not yet held before this event)
        // Win+L or a UAC prompt: the hook never sees Ctrl go up
        keys.Input(M, true, none); // typing "m" in chat, Windows says Ctrl is up
        keys.Input(M, false, none);

        Assert.Equal(0, mute);

        keys.Input(LCtrl, true, none);
        keys.Input(M, true, (Ctrl: true, Alt: false, Shift: false));
        Assert.Equal(1, mute);
    }
}
