using LoLProximityChat.Core.Services;

public class ChampionLabelsTests
{
    private static readonly Dictionary<int, string> Labels = new()
    {
        [0] = "Aatrox", [27] = "Dr_ Mundo", [55] = "Kai'Sa", [60] = "Lee Sin", [150] = "Wukong",
        [70] = "Master Yi", [80] = "Nunu _ Willump",
    };

    [Theory]
    [InlineData("Aatrox", 0)]
    [InlineData("aatrox", 0)]
    [InlineData("Kai'Sa", 55)]
    [InlineData("KaiSa", 55)]
    [InlineData("Dr. Mundo", 27)]
    [InlineData("LeeSin", 60)]
    [InlineData("MonkeyKing", 150)]
    [InlineData("Wukong", 150)]
    public void Finds_label_index_despite_formatting(string champion, int expected)
        => Assert.Equal(expected, ChampionLabels.FindIndex(Labels, champion));

    [Theory]
    [InlineData("Zed")]
    [InlineData("")]
    public void Returns_minus_one_when_unknown(string champion)
        => Assert.Equal(-1, ChampionLabels.FindIndex(Labels, champion));

    // Live API : championName est localisé, rawChampionName porte la clé interne
    [Theory]
    [InlineData("Nunu & Willump", "game_character_displayname_Nunu", 80)]
    [InlineData("Nunu et Willump", "game_character_displayname_Nunu", 80)]
    [InlineData("Maître Yi", "game_character_displayname_MasterYi", 70)]
    [InlineData("Wukong", "game_character_displayname_MonkeyKing", 150)]
    [InlineData("Aatrox", "", 0)]
    public void Matches_on_raw_champion_key_first(string champion, string raw, int expected)
        => Assert.Equal(expected, ChampionLabels.FindIndex(Labels, champion, raw));
}
