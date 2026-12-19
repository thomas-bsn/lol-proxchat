using System.Drawing;
using LoLProximityChat.Core.Models;

namespace LoLProximityChat.Core.Services
{
    // Downloads the minimap icon each player of our team wears (Community Dragon, as LoLProxChat skin-matcher.ts
    // loadTeamTemplates, f78993a) into %LocalAppData%/RiftVoice/icons, for SkinAwareScorer (#39).
    // Fails soft: a player whose icons can't be had is left out, and the scorer then matches nothing (today's behaviour).
    public static class SkinIcons
    {
        private const string CDragon = "https://raw.communitydragon.org/latest/game/assets/characters";
        public static readonly string CacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiftVoice", "icons");
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

        // Our team's players, keyed by their index in the Live API's list (names can be blank or repeated)
        public static async Task<SkinAwareScorer> LoadTeamAsync(IReadOnlyList<PlayerInfo> players)
        {
            var me = players.First(p => p.IsLocalPlayer);
            var team = players.Select((p, i) => (p, id: i.ToString())).Where(x => x.p.Team == me.Team).ToList();
            var sets = await Task.WhenAll(team.Select(async x =>
            {
                var alias = SkinMatcher.ChampionAlias(x.p.RawChampionName, x.p.ChampionName);
                try
                {
                    var listing = await ListingAsync(alias);
                    var files = SkinMatcher.IconFilesForSkin(listing, alias, x.p.SkinId);
                    var vecs = new List<float[]>();
                    foreach (var f in files)
                        if (await CardArt.FetchAsync([$"{CDragon}/{alias}/hud/{f}"], CacheDir, Http) is { } path)
                            vecs.AddRange(Templates(path));
                    Console.WriteLine($"[Skins] {x.p.ChampionName} skin {x.p.SkinId}: {string.Join(", ", files)} ({vecs.Count} templates)");
                    return new SkinMatcher.TemplateSet(x.id, vecs.ToArray());
                }
                catch (Exception e) // network, cache or a bad image: this player is left out
                {
                    Console.WriteLine($"[Skins] {x.p.ChampionName} skin {x.p.SkinId}: unavailable ({e.Message})");
                    return new SkinMatcher.TemplateSet(x.id, []);
                }
            }));
            var scorer = new SkinAwareScorer(team.First(x => x.p.IsLocalPlayer).id, team.Select(x => x.id).ToList(), sets,
                enemies: players.Count - team.Count);
            Console.WriteLine($"[Skins] matching icons: {scorer.Matching}");
            return scorer;
        }

        // The champion's hud/ listing, cached a week (it gains files with new skins); a stale copy if the network fails
        private static async Task<string> ListingAsync(string alias)
        {
            var path = Path.Combine(CacheDir, alias + ".html");
            if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromDays(7))
                return await File.ReadAllTextAsync(path);
            try
            {
                var listing = await Http.GetStringAsync($"{CDragon}/{alias}/hud/");
                Directory.CreateDirectory(CacheDir);
                await File.WriteAllTextAsync(path + ".tmp", listing);
                File.Move(path + ".tmp", path, overwrite: true);
                return listing;
            }
            catch (Exception) when (File.Exists(path)) { return await File.ReadAllTextAsync(path); }
        }

        private static float[][] Templates(string pngPath)
        {
            using var bmp = new Bitmap(pngPath);
            var (rgba, w, h) = MinimapTracker.LockBitmap(bmp);
            return SkinMatcher.IconTemplates(rgba, w, h);
        }
    }
}
