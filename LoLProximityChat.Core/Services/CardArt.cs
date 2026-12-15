using LoLProximityChat.Core.Audio;

namespace LoLProximityChat.Core.Services
{
    // Player card images: skin loading art from Data Dragon, Discord avatar, both cached on disk.
    public static class CardArt
    {
        private const string LoadingArt = "https://ddragon.leagueoflegends.com/cdn/img/champion/loading/";

        // Played skin first, then the base skin (chromas have no loading art of their own).
        // Data Dragon's champion id is the rawChampionName suffix ("game_character_displayname_MonkeyKing").
        public static IReadOnlyList<string> SplashUrls(string rawChampionName, int skinId)
        {
            var championId = rawChampionName[(rawChampionName.LastIndexOf('_') + 1)..];
            if (championId == "") return [];
            return skinId == 0
                ? [$"{LoadingArt}{championId}_0.jpg"]
                : [$"{LoadingArt}{championId}_{skinId}.jpg", $"{LoadingArt}{championId}_0.jpg"];
        }

        public static string AvatarUrl(DiscordUser user) => user.Avatar != null
            ? $"https://cdn.discordapp.com/avatars/{user.Id}/{user.Avatar}.png"
            : $"https://cdn.discordapp.com/embed/avatars/{(ulong.TryParse(user.Id, out var id) ? (id >> 22) % 6 : 0)}.png";

        // Local path of the first url that is cached or downloads, null if none does.
        public static async Task<string?> FetchAsync(IReadOnlyList<string> urls, string cacheDir, HttpClient http)
        {
            string PathOf(string url) => Path.Combine(cacheDir,
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)))[..16]
                + Path.GetExtension(new Uri(url).AbsolutePath));

            if (urls.Select(PathOf).FirstOrDefault(File.Exists) is { } cached) return cached;

            foreach (var url in urls)
            {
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
