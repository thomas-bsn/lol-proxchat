using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.Tests;

// When the mic is sent to the room (#47): push-to-talk, voice activity, mute
public class TalkGateTests
{
    [Fact]
    public void In_push_to_talk_the_mic_is_sent_only_while_the_key_is_held()
    {
        var gate = new TalkGate();
        var states = new List<MicState>();
        gate.StateChanged += states.Add;

        Assert.Equal(TalkMode.PushToTalk, gate.Mode); // default
        Assert.False(gate.Open);
        gate.PushToTalkHeld = true;
        Assert.True(gate.Open);
        gate.PushToTalkHeld = false;
        Assert.False(gate.Open);

        Assert.Equal([MicState.Talking, MicState.Ready], states);
    }

    [Fact]
    public void A_muted_mic_sends_nothing_whatever_the_mode()
    {
        var gate = new TalkGate { Muted = true, PushToTalkHeld = true };
        Assert.False(gate.Open);
        Assert.Equal(MicState.Muted, gate.State);

        gate.Mode = TalkMode.VoiceActivity;
        gate.OnLevel(1);
        Assert.False(gate.Open);
    }

    [Fact]
    public void Voice_activity_opens_above_the_threshold_and_closes_300_ms_after_the_voice_drops()
    {
        var time = new ManualTime();
        var gate = new TalkGate(time) { Mode = TalkMode.VoiceActivity, Threshold = 0.5f };

        gate.OnLevel(0.4f);
        Assert.False(gate.Open);
        gate.OnLevel(0.6f);
        Assert.True(gate.Open);

        time.Advance(TimeSpan.FromMilliseconds(250));
        gate.OnLevel(0.1f);
        Assert.True(gate.Open); // a pause between words
        time.Advance(TimeSpan.FromMilliseconds(100));
        gate.OnLevel(0.1f);
        Assert.False(gate.Open);
    }

    [Fact]
    public void Voice_activity_ignores_the_push_to_talk_key()
    {
        var gate = new TalkGate { Mode = TalkMode.VoiceActivity, PushToTalkHeld = true };
        Assert.False(gate.Open);
    }

    [Fact]
    public void The_shortcuts_drive_the_gate()
    {
        var gate = new TalkGate();
        var keys = new Hotkeys();
        gate.Follow(keys);

        keys.Input(0x56, true); // V
        Assert.True(gate.Open);
        keys.Input(0x56, false);

        keys.Input(0xA2, true); // Ctrl
        keys.Input(0x4D, true); keys.Input(0x4D, false); // M
        Assert.True(gate.Muted);
        keys.Input(0x44, true); keys.Input(0x44, false); // D
        Assert.True(gate.Deafened);
        keys.Input(0x4D, true); keys.Input(0x4D, false);
        Assert.False(gate.Muted);
    }
}
