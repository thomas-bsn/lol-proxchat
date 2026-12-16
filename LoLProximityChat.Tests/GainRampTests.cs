using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.Tests;

public class GainRampTests
{
    [Fact]
    public void A_volume_change_slides_over_50_ms_across_buffers_instead_of_jumping()
    {
        var ramp = new GainRamp(); // starts silent: a new peer is heard only once the server sends a volume
        var samples = new List<float>();
        for (var i = 0; i < 4; i++) // four 20 ms buffers of a constant signal
        {
            var buffer = Enumerable.Repeat(1f, 960).ToArray();
            ramp.Apply(buffer, target: 1f);
            samples.AddRange(buffer);
        }

        Assert.True(samples[0] < 0.01f);
        Assert.Equal(0.5f, samples[1199], 2);          // halfway at 25 ms
        Assert.Equal(1f, samples[2399], 3);            // there at 50 ms
        Assert.All(samples[2400..], s => Assert.Equal(1f, s));
        var biggestStep = samples.Zip(samples.Skip(1), (a, b) => Math.Abs(b - a)).Max();
        Assert.True(biggestStep < 0.001f, $"step {biggestStep}"); // no click
    }
}
