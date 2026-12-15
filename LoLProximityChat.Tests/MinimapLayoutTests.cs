using LoLProximityChat.Core.Services;

public class MinimapLayoutTests
{
    // Shape of League's Config/PersistedSettings.json, trimmed
    private static string Persisted(string hudSettings) => $$"""
        {
          "description": "The settings in this file are persisted server-side.",
          "files": [
            { "name": "Input.ini", "sections": [ { "name": "HUD", "settings": [ { "name": "MinimapScale", "value": "9.0000" } ] } ] },
            { "name": "Game.cfg", "sections": [
                { "name": "General", "settings": [ { "name": "Width", "value": "1920" } ] },
                { "name": "HUD", "settings": [ {{hudSettings}} ] }
            ] }
          ]
        }
        """;

    [Fact]
    public void Reads_scale_and_side_from_game_cfg_hud_section()
    {
        var layout = MinimapLayout.FromPersistedSettings(Persisted("""
            { "name": "FlipMiniMap", "value": "1" }, { "name": "MinimapScale", "value": "2.0000" }
            """));

        Assert.Equal(new MinimapLayout(2f, true), layout);
    }

    [Fact]
    public void Missing_keys_fall_back_to_league_defaults()
        => Assert.Equal(MinimapLayout.Default,
            MinimapLayout.FromPersistedSettings(Persisted("""{ "name": "ShowTimestamps", "value": "1" }""")));

    [Fact]
    public void Unreadable_file_gives_null()
        => Assert.Null(MinimapLayout.FromPersistedSettings("not json"));

    [Fact]
    public void Default_minimap_at_1080p_sits_in_the_bottom_right_corner()
        => Assert.Equal((1637, 797, 275), MinimapLayout.Default.Region(0, 0, 1920, 1080));

    [Fact]
    public void Flipped_minimap_sits_in_the_bottom_left_corner_of_the_window()
        => Assert.Equal((100 + 8, 50 + 797, 275), new MinimapLayout(1f, true).Region(100, 50, 1920, 1080));

    // Sizes measured by other projects: 1440p scale 3 ≈ 554-560 px, 1080p scale 0 ≈ 178-212 px
    [Theory]
    [InlineData(3f, 1440, 557)]
    [InlineData(0f, 1080, 200)]
    public void Size_matches_measured_minimaps(float scale, int height, int measured)
        => Assert.InRange(new MinimapLayout(scale, false).Region(0, 0, height * 16 / 9, height).Size, measured - 15, measured + 15);

    [Theory]
    [InlineData(1f, false, "bottom right, size 33")]
    [InlineData(3f, true, "bottom left, size 100")]
    public void Describes_the_setting_as_league_shows_it(float scale, bool flip, string expected)
        => Assert.Equal(expected, new MinimapLayout(scale, flip).Describe());
}
