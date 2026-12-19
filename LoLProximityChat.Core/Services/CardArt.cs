using System.Text.Json;

namespace LoLProximityChat.Core.Services
{
    // Player card images: skin loading art from Data Dragon, summoner icon, both cached on disk.
    public static class CardArt
    {
        private const string LoadingArt = "https://ddragon.leagueoflegends.com/cdn/img/champion/loading/";

        // Played skin first, then the base skin (chromas have no loading art of their own).
        // Data Dragon's champion id is the rawChampionName suffix ("game_character_displayname_MonkeyKing").
        // Without rawChampionName, the id is guessed from the displayed name ("Lee Sin" -> "LeeSin").
        // shortcut: a guess misses names that differ from the id (Wukong, Kai'Sa, localized names); map them if it matters
        public static IReadOnlyList<string> SplashUrls(string rawChampionName, int skinId, string championName = "")
        {
            var championId = rawChampionName[(rawChampionName.LastIndexOf('_') + 1)..];
            if (championId == "") championId = new string(championName.Where(char.IsAsciiLetterOrDigit).ToArray());
            if (championId == "") return [];
            return skinId == 0
                ? [$"{LoadingArt}{championId}_0.jpg"]
                : [$"{LoadingArt}{championId}_{skinId}.jpg", $"{LoadingArt}{championId}_0.jpg"];
        }

        // Data Dragon's champion file (en_US): skins and chromas by number, a chroma named "<parent skin> (<color>)".
        // A chroma has no loading art of its own: its parent skin's art is shown instead.
        public static int ArtSkinNum(string championJson, int skinId)
        {
            using var doc = JsonDocument.Parse(championJson);
            var skins = doc.RootElement.GetProperty("data").EnumerateObject().First().Value.GetProperty("skins")
                .EnumerateArray().Select(s => (Num: s.GetProperty("num").GetInt32(), Name: s.GetProperty("name").GetString() ?? ""))
                .ToList();
            var name = skins.Where(s => s.Num == skinId).Select(s => s.Name).FirstOrDefault() ?? "";
            var cut = name.LastIndexOf(" (", StringComparison.Ordinal);
            if (cut <= 0 || !name.EndsWith(')')) return skinId;
            var parent = name[..cut];
            return skins.Where(s => s.Name == parent).Select(s => (int?)s.Num).FirstOrDefault() ?? skinId;
        }

        // The skin whose art to show for this played skin (the played one if anything fails)
        public static async Task<int> ArtSkinNumAsync(string rawChampionName, int skinId, HttpClient http)
        {
            if (skinId == 0) return 0;
            try
            {
                using var versions = JsonDocument.Parse(await http.GetStringAsync("https://ddragon.leagueoflegends.com/api/versions.json"));
                var version = versions.RootElement[0].GetString();
                var championId = rawChampionName[(rawChampionName.LastIndexOf('_') + 1)..];
                return ArtSkinNum(await http.GetStringAsync(
                    $"https://ddragon.leagueoflegends.com/cdn/{version}/data/en_US/champion/{championId}.json"), skinId);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                          or KeyNotFoundException or InvalidOperationException)
            {
                Console.WriteLine($"[CardArt] skin {rawChampionName} {skinId}: {ex.Message}");
                return skinId;
            }
        }

        // The LCU's summonerIconId. Data Dragon only serves icons under a version (cdn/<version>/img/profileicon):
        // Community Dragon's "latest" needs none, so the cache key stays the same across patches.
        public static IReadOnlyList<string> SummonerIconUrls(int? iconId) => iconId is { } id
            ? [$"https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/v1/profile-icons/{id}.jpg"]
            : [];

        // Local path of the first url that is cached or downloads, null if none does.
        public static async Task<string?> FetchAsync(IReadOnlyList<string> urls, string cacheDir, HttpClient http)
        {
            string PathOf(string url) => Path.Combine(cacheDir,
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)))[..16]
                + Path.GetExtension(new Uri(url).AbsolutePath));

            // in order: a fallback cached on disk must not hide a better url not fetched yet
            foreach (var url in urls)
            {
                if (File.Exists(PathOf(url))) return PathOf(url);
                try
                {
                    using var response = await http.GetAsync(url);
                    if (!response.IsSuccessStatusCode) continue;
                    var bytes = await response.Content.ReadAsByteArrayAsync();
                    Directory.CreateDirectory(cacheDir);
                    var path = PathOf(url);
                    // temp + move: a half-written file would otherwise stay in the cache
                    await File.WriteAllBytesAsync(path + ".tmp", bytes);
                    File.Move(path + ".tmp", path, overwrite: true);
                    return path;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
                {
                    Console.WriteLine($"[CardArt] {url}: {ex.Message}");
                }
            }
            return null;
        }
    }
}
