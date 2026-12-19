using LoLProximityChat.Core.Services;

// The classifier's input crop and its scores (#52)
public class ChampionScoresTests
{
    [Fact]
    public void A_32px_icon_is_copied_as_planar_rgb()
    {
        int w = 40, h = 40;
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            rgba[(y * w + x) * 4] = (byte)x; // red = column, green/blue 0
        rgba[(20 * w + 4) * 4 + 2] = 255;    // one blue pixel at (4, 20)

        var t = ChampionScores.Crop(rgba, w, h, 20, 20, 32); // box (4..35, 4..35)

        Assert.Equal(3 * 32 * 32, t.Length);
        Assert.Equal(4 / 255f, t[0], 5);                         // R plane, (0,0) = column 4
        Assert.Equal(35 / 255f, t[31], 5);                       // R plane, (31,0) = column 35
        Assert.Equal(1f, t[2 * 32 * 32 + 16 * 32 + 0], 5);       // B plane, (0,16) = pixel (4,20)
        Assert.Equal(0f, t[32 * 32 + 16 * 32 + 0], 5);           // G plane stays 0
    }

    [Fact]
    public void A_box_past_the_edge_is_kept_inside_the_frame()
    {
        var rgba = Enumerable.Repeat((byte)255, 50 * 50 * 4).ToArray();
        Assert.All(ChampionScores.Crop(rgba, 50, 50, 2, 48, 31), v => Assert.Equal(1f, v, 5));
    }

    [Fact]
    public void Softmax_gives_the_class_probability()
    {
        Assert.Equal(0.5f, ChampionScores.Softmax(new[] { 1f, 1f }, 0), 5);
        Assert.Equal(1 / (1 + MathF.E), ChampionScores.Softmax(new[] { 0f, 1f }, 0), 5);
    }

    [Fact]
    public void Team_suppression_lowers_an_icon_read_as_a_teammate_only()
    {
        var teammate = new[] { 2f, 3f, 0f };  // reads as class 1, our teammate
        var ours     = new[] { 3f, 2f, 0f };
        var stranger = new[] { 2f, 0f, 3f };  // class 2 is not on our team

        Assert.Equal(ChampionScores.Softmax(teammate, 0) / MathF.E, ChampionScores.TeamSuppressed(teammate, 0, new[] { 1, -1 }), 5);
        Assert.Equal(ChampionScores.Softmax(ours, 0), ChampionScores.TeamSuppressed(ours, 0, new[] { 1 }), 5);
        Assert.Equal(ChampionScores.Softmax(stranger, 0), ChampionScores.TeamSuppressed(stranger, 0, new[] { 0, 1 }), 5);
    }
}
