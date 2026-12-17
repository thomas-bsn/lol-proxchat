using LoLProximityChat.Core.Services;

namespace LoLProximityChat.Tests.Cv;

// Which shapes on the minimap count as an own-team champion icon (#39)
public class IconDetectionTests
{
    private static List<MinimapDetector.Blob> TealIcons(MinimapScene s)
        => MinimapDetector.FindIcons(s.Rgba, MinimapScene.Size, MinimapScene.Size, MinimapScene.IconDiam)
            .Where(b => b.Teal).ToList();

    [Fact]
    public void An_ally_ring_is_an_icon_at_its_centre()
    {
        var icon = Assert.Single(TealIcons(new MinimapScene().Ally(100, 120)));
        Assert.InRange(icon.Cx, 99, 101);
        Assert.InRange(icon.Cy, 119, 121);
    }

    [Fact]
    public void A_turret_is_not_an_icon() => Assert.Empty(TealIcons(new MinimapScene().Turret(100, 120)));

    [Fact]
    public void A_minion_wave_is_not_an_icon() => Assert.Empty(TealIcons(new MinimapScene().Minions(100, 120)));

    [Fact]
    public void An_icon_whose_art_is_teal_still_counts()
    {
        var icon = Assert.Single(TealIcons(new MinimapScene().TealArt(100, 120).Ally(100, 120)));
        Assert.InRange(icon.Cx, 98, 102);
        Assert.InRange(icon.Cy, 118, 122);
    }

    [Fact]
    public void Only_the_ring_survives_among_a_turret_and_minions()
    {
        var icon = Assert.Single(TealIcons(new MinimapScene().Turret(40, 40).Minions(200, 60).Ally(130, 200)));
        Assert.InRange(icon.Cx, 129, 131);
    }

    [Fact]
    public void Annulus_is_positive_for_a_ring_and_negative_for_a_filled_disc()
    {
        // mask of 1 = teal; r = 12
        byte[] Mask(Func<int, int, bool> on)
        {
            var m = new byte[40 * 40];
            for (int y = 0; y < 40; y++) for (int x = 0; x < 40; x++) if (on(x, y)) m[y * 40 + x] = 1;
            return m;
        }
        double D(int x, int y) => Math.Sqrt((x - 20) * (x - 20) + (y - 20) * (y - 20));

        var ring = MinimapDetector.Annulus(Mask((x, y) => D(x, y) >= 9.4 && D(x, y) <= 12), 40, 40, 20, 20, 12);
        var disc = MinimapDetector.Annulus(Mask((x, y) => D(x, y) <= 12), 40, 40, 20, 20, 12);
        var none = MinimapDetector.Annulus(Mask((_, _) => false), 40, 40, 20, 20, 12);

        Assert.True(ring.RingTeal > 0.5 && ring.CenterTeal < 0.1 && ring.Score > 0.4);
        Assert.True(disc.CenterTeal > 0.8 && disc.Score < 0);
        Assert.Equal(0, none.Score);
    }
}
