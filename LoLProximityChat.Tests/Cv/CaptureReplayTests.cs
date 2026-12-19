using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using LoLProximityChat.Core.Services;
using Microsoft.ML.OnnxRuntime;

namespace LoLProximityChat.Tests.Cv;

// Replays a capture recorder folder (samples.jsonl + minimap/*.png, unzipped) through MinimapDetector the way
// MinimapTracker drives it: every frame in order, its game time as the clock, the real ONNX model as classifier.
// Riot art: the frames are never committed, so this only runs with RIFTVOICE_CAPTURES=<folder>.
// Writes <folder>/replay.csv (or RIFTVOICE_REPLAY_OUT): one row per frame.
public class CaptureReplayTests
{
    private static readonly string? Folder = Environment.GetEnvironmentVariable("RIFTVOICE_CAPTURES");

    public sealed class CapturesFactAttribute : FactAttribute
    {
        public CapturesFactAttribute() { if (Folder == null) Skip = "RIFTVOICE_CAPTURES not set"; }
    }

    [CapturesFact]
    public void Replay()
    {
        var models = Path.Combine(AppContext.BaseDirectory, "Models");
        var labels = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(models, "champion_labels.json")))!
            .ToDictionary(kv => int.Parse(kv.Key), kv => kv.Value);
        using var session = new InferenceSession(Path.Combine(models, "champion_classifier.onnx"));
        bool noModel = Environment.GetEnvironmentVariable("RIFTVOICE_NO_MODEL") == "1";
        // RIFTVOICE_LIVE_RATE=1: each frame is also fed every 220 ms after the previous one (TrackerLoop's rate), so the
        // 500 ms classifier and the timers tick as live; the pictures are still the recorder's ~1 a second
        bool liveRate = Environment.GetEnvironmentVariable("RIFTVOICE_LIVE_RATE") == "1";
        double fedAt = -1;
        // RIFTVOICE_TEAM=1: teammates from roster.json, for team suppression
        List<int>? team = null;
        if (Environment.GetEnvironmentVariable("RIFTVOICE_TEAM") == "1")
        {
            var roster = JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder!, "roster.json"))).RootElement.EnumerateArray().ToList();
            var me = roster.First(p => p.GetProperty("IsLocalPlayer").GetBoolean());
            team = roster.Where(p => !p.GetProperty("IsLocalPlayer").GetBoolean() && p.GetProperty("team").GetString() == me.GetProperty("team").GetString())
                .Select(p => ChampionLabels.FindIndex(labels, p.GetProperty("championName").GetString()!, p.GetProperty("rawChampionName").GetString()!)).ToList();
        }

        // RIFTVOICE_SKIN_ICONS=<folder>: Community Dragon's hud/ listing as <alias>.html and its icons, for skin matching
        SkinAwareScorer? skins = null;
        if (Environment.GetEnvironmentVariable("RIFTVOICE_SKIN_ICONS") is { } iconDir)
        {
            var roster = JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder!, "roster.json"))).RootElement.EnumerateArray().ToList();
            var me = roster.First(p => p.GetProperty("IsLocalPlayer").GetBoolean());
            var mates = roster.Select((p, i) => (p, id: i.ToString()))
                .Where(x => x.p.GetProperty("team").GetString() == me.GetProperty("team").GetString()).ToList();
            var sets = mates.Select(x =>
            {
                var alias = SkinMatcher.ChampionAlias(x.p.GetProperty("rawChampionName").GetString()!, x.p.GetProperty("championName").GetString()!);
                var files = SkinMatcher.IconFilesForSkin(File.ReadAllText(Path.Combine(iconDir, alias + ".html")), alias, x.p.GetProperty("skinID").GetInt32());
                return new SkinMatcher.TemplateSet(x.id, files.SelectMany(f =>
                {
                    var (px, iw, ih) = PngReader.Read(Path.Combine(iconDir, f));
                    return SkinMatcher.IconTemplates(px, iw, ih);
                }).ToArray());
            }).ToList();
            skins = new SkinAwareScorer(mates.First(x => x.p.GetProperty("IsLocalPlayer").GetBoolean()).id, mates.Select(x => x.id).ToList(), sets, enemies: roster.Count - mates.Count);
        }

        var samples = File.ReadLines(Path.Combine(Folder!, "samples.jsonl")).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        var d = new MinimapDetector();
        if (skins != null) d.IsTeammate = skins.IsTeammate;
        var csv = new StringBuilder("file,gameTime,dead,state,seen,sent,x,y,jumpPxPerS,processMs,classifyMs,raw,camera,events\n");
        var log = new StringWriter();
        var stdout = Console.Out;
        (float x, float y)? prev = null; double prevT = 0, seenAt = double.NegativeInfinity;
        var times = new List<double>();
        try
        {
            Console.SetOut(log);
            foreach (var s in samples)
            {
                int cls = ChampionLabels.FindIndex(labels, s.GetProperty("champion").GetString()!, s.GetProperty("rawChampion").GetString()!);
                var (rgba, w, h) = PngReader.Read(Path.Combine(Folder!, s.GetProperty("file").GetString()!));
                double t = s.GetProperty("gameTime").GetDouble() * 1000, clsMs = 0;
                string raw = "";
                Func<IReadOnlyList<MinimapDetector.Blob>, float[]>? classify = noModel || cls < 0 ? null : icons =>
                {
                    var sw = Stopwatch.StartNew();
                    var r = icons.Select(b => ChampionClassifier.Score(session, cls, rgba, w, h, b, team)).ToArray();
                    if (skins != null) r = skins.Rescore(rgba, w, h, icons, r, t);
                    clsMs = sw.Elapsed.TotalMilliseconds;
                    raw = string.Join(" ", icons.Select((b, i) => FormattableString.Invariant($"{b.Cx:F0}:{b.Cy:F0}:{r[i]:F3}")));
                    return r;
                };
                d.Dead = s.GetProperty("dead").GetBoolean(); // as GameSessionViewModel passes the Live API's isDead
                if (liveRate && fedAt >= 0) for (double tl = fedAt + 220; tl < t; tl += 220) d.Process(rgba, w, h, tl, classify);
                fedAt = t;
                var watch = Stopwatch.StartNew();
                d.Process(rgba, w, h, t, classify);
                double ms = watch.Elapsed.TotalMilliseconds;
                times.Add(ms - clsMs);
                if (d.Seen) seenAt = t;

                var px = d.LastPixel;
                double jump = px is { } p && prev is { } q && t > prevT
                    ? Math.Sqrt((p.x - q.x) * (p.x - q.x) + (p.y - q.y) * (p.y - q.y)) / ((t - prevT) / 1000) : 0;
                if (px != null) { prev = px; prevT = t; }
                var events = log.ToString().Replace("\r", "").Replace("\n", " | ").Replace(",", ";").Trim(' ', '|');
                log.GetStringBuilder().Clear();
                csv.Append(string.Join(",", Path.GetFileName(s.GetProperty("file").GetString()), (t / 1000).ToString("F1", CultureInfo.InvariantCulture),
                    s.GetProperty("dead").GetBoolean() ? 1 : 0, d.State, d.Seen ? 1 : 0, t - seenAt <= MinimapTracker_LostAfterMs ? 1 : 0,
                    px?.x.ToString("F0", CultureInfo.InvariantCulture) ?? "", px?.y.ToString("F0", CultureInfo.InvariantCulture) ?? "",
                    jump.ToString("F0", CultureInfo.InvariantCulture), (ms - clsMs).ToString("F2", CultureInfo.InvariantCulture),
                    clsMs.ToString("F2", CultureInfo.InvariantCulture), raw,
                    d.CameraBox is { } cb ? $"{cb.x0}:{cb.y0}:{cb.x1}:{cb.y1}" : "", events)).Append('\n');
            }
        }
        finally { Console.SetOut(stdout); }

        File.WriteAllText(Environment.GetEnvironmentVariable("RIFTVOICE_REPLAY_OUT") ?? Path.Combine(Folder!, "replay.csv"), csv.ToString());
        times.Sort();
        if (skins != null) Console.WriteLine($"Skin match: matching {skins.Matching}, icons ours {skins.Tally.Self}, a teammate's {skins.Tally.Teammate}, unsure {skins.Tally.Unsure}");
        Console.WriteLine($"Replayed {samples.Count} frames, Process() without the model: median {times[times.Count / 2]:F2} ms, p95 {times[(int)(times.Count * 0.95)]:F2} ms");
    }

    // MinimapTracker.LostAfter (2 s), which can't be linked here (System.Drawing)
    private const double MinimapTracker_LostAfterMs = 2000;
}
