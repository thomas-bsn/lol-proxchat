using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.Tests;

// What the audio settings do to the sound, between the devices and the room (#46)
public class LocalAudioTests
{
    private static float[] Constant(float value, int ms) => Enumerable.Repeat(value, ms * 48).ToArray();

    [Fact]
    public void The_level_bar_gets_a_value_every_50_ms_on_a_60_dB_scale()
    {
        var audio = new LocalAudio();
        var levels = new List<float>();
        audio.LevelChanged += levels.Add;

        audio.ProcessMic(Constant(0.1f, 100)); // -20 dBFS
        audio.ProcessMic(Constant(0f, 50));

        Assert.Equal(3, levels.Count); // 20 Hz
        Assert.Equal(2 / 3f, levels[1], 2);    // -20 dB of 60
        Assert.Equal(0f, levels[2]);           // silence: empty bar
    }

    [Fact]
    public void The_input_gain_scales_the_mic_and_never_sends_past_full_scale()
    {
        var audio = new LocalAudio { InputGain = 2 };
        var quiet = Constant(0.3f, 100);
        var loud = Constant(0.8f, 20);

        audio.ProcessMic(quiet);
        audio.ProcessMic(loud);

        Assert.Equal(0.6f, quiet[^1], 3);
        Assert.All(loud, s => Assert.Equal(1f, s));
    }

    [Fact]
    public void The_output_volume_scales_the_room_and_never_plays_past_full_scale()
    {
        var audio = new LocalAudio { OutputVolume = 0.5f };
        var room = Constant(0.8f, 100);
        audio.ProcessSpeakers(room);
        Assert.Equal(0.4f, room[^1], 3);

        audio.OutputVolume = 2;
        var loud = Constant(0.9f, 200);
        audio.ProcessSpeakers(loud);
        Assert.Equal(1f, loud[^1]);
    }

    [Fact]
    public void With_monitoring_on_the_player_hears_their_own_mic_after_the_input_gain()
    {
        var audio = new LocalAudio { InputGain = 0.5f };
        audio.ProcessMic(Constant(0.5f, 100));
        var speakers = Constant(0f, 100);
        audio.ProcessSpeakers(speakers);
        Assert.All(speakers, s => Assert.Equal(0f, s)); // off by default

        audio.Monitor = true;
        audio.ProcessMic(Constant(0.5f, 100));
        audio.ProcessSpeakers(speakers);
        Assert.Equal(0.25f, speakers.Max(), 3);
    }
}
