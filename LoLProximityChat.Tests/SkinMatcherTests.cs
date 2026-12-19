using LoLProximityChat.Core.Services;

// Skin matching: is this own-team icon ours, a teammate's, or unsure (#39, LoLProxChat skin-matcher.ts f78993a)
public class SkinMatcherTests
{
    // Community Dragon's zed/hud/ listing (Dec 2026), trimmed
    private const string ZedListing =
        "<a href=\"zed_circle_0.png\">zed_circle_0.png</a> <a href=\"zed_circle_13.png\">zed_circle_13.png</a> " +
        "<a href=\"zed_circle_15.png\">zed_circle_15.png</a> <a href=\"zed_circle_30.png\">zed_circle_30.png</a> " +
        "<a href=\"zed_square_0.png\">zed_square_0.png</a>";

    [Fact]
    public void A_skin_with_its_own_icon_uses_it()
        => Assert.Equal(new[] { "zed_circle_13.png" }, SkinMatcher.IconFilesForSkin(ZedListing, "zed", 13));

    [Fact]
    public void A_chroma_gets_the_highest_icon_below_it_and_the_base_one()
        // skin 29 (Galaxy Slayer Merc chroma) is drawn with the base icon in game: the base must be among them
        => Assert.Equal(new[] { "zed_circle_0.png", "zed_circle_15.png" }, SkinMatcher.IconFilesForSkin(ZedListing, "zed", 29));

    [Fact]
    public void Forms_and_legacy_base_names_are_kept_ability_icons_are_not()
    {
        const string listing = "cryophoenix_circle.png anivia_circle_1.png anivia_certaindeath_circle.png";
        Assert.Equal(new[] { "cryophoenix_circle.png" }, SkinMatcher.IconFilesForSkin(listing, "anivia", 0));
        Assert.Equal(new[] { "kayn_ass_circle_0.png", "kayn_circle_0.png" },
            SkinMatcher.IconFilesForSkin("kayn_circle_0.png kayn_ass_circle_0.png kayn_slay_circle_8.png", "kayn", 0));
    }

    [Fact]
    public void The_alias_comes_from_the_raw_champion_name()
    {
        Assert.Equal("monkeyking", SkinMatcher.ChampionAlias("game_character_displayname_MonkeyKing", "Wukong"));
        Assert.Equal("leesin", SkinMatcher.ChampionAlias("", "Lee Sin"));
    }

    // ── Matching (synthetic icons: Riot art is never committed) ──────────

    private const int Size = 367; // the minimap of the real capture
    private static readonly int Diam = MinimapDetector.IconDiamFor(Size);

    // A 128 px icon like Community Dragon's: opaque disc on transparent corners, its own pattern
    private static byte[] Icon(int seed)
    {
        var rgba = new byte[128 * 128 * 4];
        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 128; x++)
        {
            int i = (y * 128 + x) * 4;
            double u = x / 128.0, v = y / 128.0;
            rgba[i] = (byte)(127 + 120 * Math.Sin(6 * u * (seed + 1) + seed));
            rgba[i + 1] = (byte)(127 + 120 * Math.Cos(5 * v * (seed + 2) - 2 * seed));
            rgba[i + 2] = (byte)(127 + 120 * Math.Sin(4 * (u + v) * (seed % 3 + 1) + 3 * seed));
            rgba[i + 3] = (byte)(double.Hypot(x - 63.5, y - 63.5) <= 64 ? 255 : 0);
        }
        return rgba;
    }

    // The minimap: dark grass, the icon shown at 90 % zoom inside a teal ring, centred on (cx, cy)
    private static byte[] Frame(params (byte[] icon, float cx, float cy)[] icons)
    {
        var f = new byte[Size * Size * 4];
        for (int i = 0; i < f.Length; i += 4) (f[i], f[i + 1], f[i + 2], f[i + 3]) = (30, 50, 30, 255);
        foreach (var (icon, cx, cy) in icons)
            for (int y = (int)(cy - Diam / 2f) - 1; y <= cy + Diam / 2f + 1; y++)
            for (int x = (int)(cx - Diam / 2f) - 1; x <= cx + Diam / 2f + 1; x++)
            {
                double r = double.Hypot(x + 0.5 - cx, y + 0.5 - cy);
                if (r > Diam / 2.0) continue;
                int o = (y * Size + x) * 4;
                if (r > Diam / 2.0 - 2) { (f[o], f[o + 1], f[o + 2]) = (40, 160, 200); continue; }
                int sx = Math.Clamp((int)(64 + (x + 0.5 - cx) / Diam * 128 * 0.9), 0, 127);
                int sy = Math.Clamp((int)(64 + (y + 0.5 - cy) / Diam * 128 * 0.9), 0, 127);
                int s = (sy * 128 + sx) * 4;
                (f[o], f[o + 1], f[o + 2]) = (icon[s], icon[s + 1], icon[s + 2]);
            }
        return f;
    }

    private static SkinMatcher.TemplateSet Set(string id, int seed) => new(id, SkinMatcher.IconTemplates(Icon(seed), 128, 128));
    private static readonly SkinMatcher.TemplateSet[] Team = [Set("zed", 1), Set("veigar", 2), Set("xerath", 3)];

    [Fact]
    public void An_icon_on_the_minimap_is_matched_to_the_teammate_wearing_it()
    {
        var f = Frame((Icon(2), 100.6f, 200.3f));
        Assert.Equal("veigar", SkinMatcher.WhoseIcon(f, Size, Size, 101, 200, Diam, Team)); // centre off by a pixel
    }

    [Fact]
    public void An_icon_nobody_on_the_team_wears_is_left_undecided()
        => Assert.Null(SkinMatcher.WhoseIcon(Frame((Icon(7), 100, 200)), Size, Size, 100, 200, Diam, Team));

    private static MinimapDetector.Blob At(float cx, float cy) => new(true, 300, cx, cy, (int)cx - 15, (int)cx + 15, (int)cy - 15, (int)cy + 15, 0.8f);

    [Fact]
    public void The_scorer_vouches_for_our_icon_zeroes_a_teammates_and_keeps_the_model_when_unsure()
    {
        var scorer = new SkinAwareScorer("zed", ["zed", "veigar", "xerath"], Team);
        var f = Frame((Icon(1), 60, 60), (Icon(2), 160, 160), (Icon(7), 260, 260));

        var scores = scorer.Rescore(f, Size, Size, [At(60, 60), At(160, 160), At(260, 260)], [0.13f, 0.4f, 0.3f], 0);

        Assert.Equal(new[] { SkinAwareScorer.SelfRaw, 0f, 0.3f }, scores);
    }

    [Fact]
    public void Alone_on_our_team_the_scorer_still_vouches_for_our_icon()
    {
        // a 1v1 custom: the only ally icon to recover a wrong lock with is ours
        var scorer = new SkinAwareScorer("zed", ["zed"], Team, enemies: 1);
        var f = Frame((Icon(1), 60, 60), (Icon(7), 260, 260));

        var scores = scorer.Rescore(f, Size, Size, [At(60, 60), At(260, 260)], [0.13f, 0.3f], 0);

        Assert.Equal(new[] { SkinAwareScorer.SelfRaw, 0.3f }, scores);
    }

    [Fact]
    public void Alone_on_our_team_facing_a_full_side_the_scorer_keeps_the_model()
    {
        // 1 vs 4: more likely a roster the live API gave half of; any icon over the match floor would pass for ours
        var scorer = new SkinAwareScorer("zed", ["zed"], Team, enemies: 4);
        Assert.False(scorer.Matching);
    }

    [Fact]
    public void Without_every_teammates_icon_the_scorer_keeps_the_model()
    {
        // Warwick's icon could not be had: his icon could pass for ours against the rest
        var scorer = new SkinAwareScorer("zed", ["zed", "veigar", "xerath", "warwick"], Team);
        var f = Frame((Icon(1), 60, 60));
        Assert.Equal(new[] { 0.13f }, scorer.Rescore(f, Size, Size, [At(60, 60)], [0.13f], 0));
    }

    [Fact]
    public void An_icon_called_a_teammates_twice_in_a_row_is_set_aside_once_when_picking()
    {
        // tracking-helpers.ts TeammateVerdicts: one run passes it over when scanning, two leave a lock, 2 s TTL
        var scorer = new SkinAwareScorer("zed", ["zed", "veigar", "xerath"], Team);
        var f = Frame((Icon(1), 60, 60), (Icon(2), 160, 160));
        scorer.Rescore(f, Size, Size, [At(60, 60), At(160, 160)], [0f, 0f], 1000);
        Assert.True(scorer.IsTeammate(161, 160, 1500, scanning: true));
        Assert.False(scorer.IsTeammate(161, 160, 1500, scanning: false));
        Assert.False(scorer.IsTeammate(60, 60, 1500, scanning: true)); // ours

        scorer.Rescore(f, Size, Size, [At(60, 60), At(162, 160)], [0f, 0f], 1500);
        Assert.True(scorer.IsTeammate(162, 160, 2000, scanning: false));
        Assert.False(scorer.IsTeammate(162, 160, 3600, scanning: false)); // stale
    }

    [Fact]
    public void An_unsure_run_keeps_the_verdict_without_adding_to_it()
    {
        var scorer = new SkinAwareScorer("zed", ["zed", "veigar", "xerath"], Team);
        var mate = Frame((Icon(2), 160, 160));
        scorer.Rescore(mate, Size, Size, [At(160, 160)], [0f], 1000);
        scorer.Rescore(Frame(), Size, Size, [At(160, 160)], [0f], 1500); // icon hidden: unsure
        Assert.True(scorer.IsTeammate(160, 160, 1600, scanning: true));
        Assert.False(scorer.IsTeammate(160, 160, 1600, scanning: false));
    }
}
