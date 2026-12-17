using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.Tests;

public class JitterBufferTests
{
    const int Ms = 48; // samples per millisecond at 48 kHz

    static float[] Frame(float value, int ms = 20) => Enumerable.Repeat(value, ms * Ms).ToArray();

    static float[] Play(JitterBuffer buffer, int ms)
    {
        var output = new float[ms * Ms];
        buffer.Read(output);
        return output;
    }

    [Fact]
    public void Plays_silence_until_the_target_is_buffered_then_the_voice_in_order()
    {
        var buffer = new JitterBuffer();
        buffer.Write(Frame(0.1f));
        Assert.All(Play(buffer, 10), s => Assert.Equal(0f, s)); // 20 ms < 40 ms target

        buffer.Write(Frame(0.2f));
        var played = Play(buffer, 40);
        Assert.Equal(0.1f, played[0]);
        Assert.Equal(0.2f, played[^1]);
    }

    [Fact]
    public void Running_dry_waits_for_a_bigger_buffer_before_playing_again()
    {
        var buffer = new JitterBuffer();
        buffer.Write(Frame(0.1f, 40));
        Play(buffer, 60); // 20 ms short: the network is late

        Assert.Equal(60, buffer.TargetMs);
        buffer.Write(Frame(0.2f, 40));
        Assert.All(Play(buffer, 10), s => Assert.Equal(0f, s)); // 40 ms < 60 ms: still buffering
        buffer.Write(Frame(0.2f, 20));
        Assert.Equal(0.2f, Play(buffer, 10)[0]);
    }

    [Fact]
    public void A_burst_is_cut_back_to_the_target_so_the_lag_never_builds_up()
    {
        var buffer = new JitterBuffer();
        buffer.Write(Frame(0.1f, 60)); // 40 ms target + 60 ms slack is the limit: kept
        Assert.Equal(60, buffer.BufferedMs);
        buffer.Write(Frame(0.2f, 60)); // 120 ms: over, the oldest voice goes

        Assert.Equal(40, buffer.BufferedMs);
        Assert.Equal(0.2f, Play(buffer, 10)[0]);
    }

    [Fact]
    public void The_target_comes_back_down_after_ten_steady_seconds()
    {
        var buffer = new JitterBuffer();
        buffer.Write(Frame(0.1f, 40));
        Play(buffer, 60); // dry once: 60 ms target
        buffer.Write(Frame(0.1f, 60));
        for (var t = 0; t < 10_000; t += 20)
        {
            buffer.Write(Frame(0.1f));
            Play(buffer, 20);
        }

        Assert.Equal(40, buffer.TargetMs);
    }

    [Fact]
    public void After_the_sender_stops_for_a_while_its_voice_plays_again_once_buffered()
    {
        // #63: a speaker stops sending while we are out of range, then comes back; RTP timestamps are not used
        var buffer = new JitterBuffer();
        buffer.Write(Frame(0.1f, 40));
        Play(buffer, 40);
        for (var i = 0; i < 100; i++) Play(buffer, 20); // 2 s of nothing: silence, one dry run only

        Assert.Equal(60, buffer.TargetMs);
        buffer.Write(Frame(0.2f, 60));
        Assert.Equal(0.2f, Play(buffer, 20)[0]);
    }
}
