using System.Net;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.Tests;

public class CardArtTests
{
    [Fact]
    public void Splash_urls_try_the_played_skin_then_the_base_skin()
    {
        Assert.Equal(
            [
                "https://ddragon.leagueoflegends.com/cdn/img/champion/loading/MonkeyKing_7.jpg",
                "https://ddragon.leagueoflegends.com/cdn/img/champion/loading/MonkeyKing_0.jpg",
            ],
            CardArt.SplashUrls("game_character_displayname_MonkeyKing", 7));
    }

    // Data Dragon's champion/Zed.json (trimmed): chromas are numbered among the skins
    private const string ZedJson = """
        { "data": { "Zed": { "skins": [
            { "num": 0, "name": "default" },
            { "num": 13, "name": "Galaxy Slayer Zed", "chromas": true },
            { "num": 29, "name": "Galaxy Slayer Zed (Merc)", "chromas": false },
            { "num": 30, "name": "Prestige PROJECT: Zed", "chromas": false }
        ] } } }
        """;

    [Fact]
    public void A_chroma_shows_its_parent_skin_art()
        => Assert.Equal(13, CardArt.ArtSkinNum(ZedJson, 29));

    [Fact]
    public void A_skin_shows_its_own_art()
        => Assert.Equal(30, CardArt.ArtSkinNum(ZedJson, 30));

    [Fact]
    public void A_skin_missing_from_data_dragon_keeps_its_number()
        => Assert.Equal(99, CardArt.ArtSkinNum(ZedJson, 99));

    [Fact]
    public void Base_skin_has_a_single_splash_url()
    {
        Assert.Equal(
            ["https://ddragon.leagueoflegends.com/cdn/img/champion/loading/LeeSin_0.jpg"],
            CardArt.SplashUrls("game_character_displayname_LeeSin", 0));
    }

    [Fact]
    public void Without_the_raw_name_the_displayed_name_gives_the_id()
    {
        Assert.Equal(
            ["https://ddragon.leagueoflegends.com/cdn/img/champion/loading/Aatrox_0.jpg"],
            CardArt.SplashUrls("", 0, "Aatrox"));
        Assert.Equal(
            ["https://ddragon.leagueoflegends.com/cdn/img/champion/loading/LeeSin_0.jpg"],
            CardArt.SplashUrls("", 0, "Lee Sin"));
    }

    [Fact]
    public void Unknown_champion_has_no_splash_url()
    {
        Assert.Empty(CardArt.SplashUrls("", 3));
    }

    [Fact]
    public void Summoner_icon_url_is_community_dragons_versionless_one()
        => Assert.Equal(["https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/v1/profile-icons/29.jpg"],
            CardArt.SummonerIconUrls(29));

    [Fact]
    public void Unknown_summoner_icon_has_no_url()
        => Assert.Empty(CardArt.SummonerIconUrls(null));

    // Answers 200 for the listed urls, 404 otherwise; records every request
    private class FakeHandler(params string[] found) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Requests.Add(url);
            return Task.FromResult(found.Contains(url)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static string NewCacheDir() => Path.Combine(Path.GetTempPath(), "cardart-" + Guid.NewGuid());

    [Fact]
    public async Task Fetch_falls_back_to_the_next_url_and_caches_on_disk()
    {
        var dir = NewCacheDir();
        var handler = new FakeHandler("https://x/b.jpg");
        var http = new HttpClient(handler);

        var path = await CardArt.FetchAsync(["https://x/a.jpg", "https://x/b.jpg"], dir, http);

        Assert.NotNull(path);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
        Assert.Equal(["https://x/a.jpg", "https://x/b.jpg"], handler.Requests);

        // second time: b served from disk, only a is asked again
        handler.Requests.Clear();
        Assert.Equal(path, await CardArt.FetchAsync(["https://x/a.jpg", "https://x/b.jpg"], dir, http));
        Assert.Equal(["https://x/a.jpg"], handler.Requests);
    }

    [Fact]
    public async Task A_cached_fallback_does_not_hide_the_first_url()
    {
        var dir = NewCacheDir();
        var http = new HttpClient(new FakeHandler("https://x/a.jpg", "https://x/b.jpg"));
        var fallback = await CardArt.FetchAsync(["https://x/b.jpg"], dir, http); // e.g. the base skin, shown earlier

        Assert.NotEqual(fallback, await CardArt.FetchAsync(["https://x/a.jpg", "https://x/b.jpg"], dir, http));
    }

    [Fact]
    public async Task Fetch_returns_null_when_no_url_answers()
    {
        var http = new HttpClient(new FakeHandler());
        Assert.Null(await CardArt.FetchAsync(["https://x/a.jpg"], NewCacheDir(), http));
    }
}
