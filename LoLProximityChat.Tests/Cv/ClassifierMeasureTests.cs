using System.Globalization;
using System.Text.Json;
using LoLProximityChat.Core.Services;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Xunit.Abstractions;

namespace LoLProximityChat.Tests.Cv;

// #52: the champion classifier on a real game recorded by the capture recorder. Does nothing unless RIFTVOICE_CAPTURES
// points at an unzipped bundle (Riot art: never committed). Labels: RIFTVOICE_LABELS or <captures>/labels.csv,
// "file,cx,cy,champion" per ally icon (icon centres from MinimapDetector.FindIcons). Without labels it writes
// labels.todo.csv, the icons of every 20th frame, to fill in by looking at the frames.
public class ClassifierMeasureTests(ITestOutputHelper output)
{
    private static readonly string ModelDir = Path.Combine(AppContext.BaseDirectory, "Models");

    [Fact]
    public void Classifier_on_real_captures()
    {
        var dir = Environment.GetEnvironmentVariable("RIFTVOICE_CAPTURES");
        if (string.IsNullOrEmpty(dir)) return;
        var labelsPath = Environment.GetEnvironmentVariable("RIFTVOICE_LABELS") ?? Path.Combine(dir, "labels.csv");
        if (!File.Exists(labelsPath)) { WriteTodo(dir); return; }

        var labels = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(ModelDir, "champion_labels.json")))!
            .ToDictionary(kv => int.Parse(kv.Key), kv => kv.Value);
        var rows = File.ReadAllLines(labelsPath).Skip(1).Select(l => l.Split(','))
            .Select(c => (file: c[0], cx: float.Parse(c[1], CultureInfo.InvariantCulture), cy: float.Parse(c[2], CultureInfo.InvariantCulture),
                          cls: c[3] == "none" ? -2 : ChampionLabels.FindIndex(labels, c[3])))
            .Where(r => r.cls != -1).ToList(); // "stack" (merged icons) and unknown names left out; "none" = not an icon
        var team = rows.Select(r => r.cls).Where(c => c >= 0).Distinct().ToArray();
        var none = rows.Where(r => r.cls == -2).ToList();
        rows = rows.Where(r => r.cls >= 0).ToList();
        var zed = ChampionLabels.FindIndex(labels, "Zed");
        using var session = new InferenceSession(Path.Combine(ModelDir, "champion_classifier.onnx"));
        var frames = rows.Concat(none).Select(r => r.file).Distinct().ToDictionary(f => f, f => PngReader.Read(Path.Combine(dir, f)));

        output.WriteLine($"{rows.Count} labelled icons (+{none.Count} false icons) in {frames.Count} frames: " +
                         string.Join(", ", rows.GroupBy(r => labels[r.cls]).Select(g => $"{g.Key} {g.Count()}")));
        // scale = crop side / icon diameter, dx/dy = offset in pixels, bilinear = his canvas drawImage instead of nearest
        foreach (var (name, scale, dx, dy, bilinear) in new[]
                 {
                     ("ours (1.0, nearest)", 1.0f, 0, 0, false), ("0.9", 0.9f, 0, 0, false), ("1.1", 1.1f, 0, 0, false),
                     ("1.2", 1.2f, 0, 0, false), ("+1,+1", 1.0f, 1, 1, false), ("-1,-1", 1.0f, -1, -1, false),
                     ("+2,0", 1.0f, 2, 0, false), ("0,+2", 1.0f, 0, 2, false),
                     ("bilinear (his drawImage)", 1.0f, 0, 0, true), ("bilinear 0.9", 0.9f, 0, 0, true), ("bilinear 1.1", 1.1f, 0, 0, true),
                     ("bilinear +1,+1", 1.0f, 1, 1, true), ("bilinear +1,0", 1.0f, 1, 0, true), ("bilinear 0,+1", 1.0f, 0, 1, true),
                 })
        {
            var scored = rows.Concat(none).Select(r =>
            {
                var (rgba, w, h) = frames[r.file];
                var logits = Logits(session, Crop(rgba, w, h, r.cx + dx, r.cy + dy, MinimapDetector.IconDiamFor(w) * scale, bilinear));
                return (r.file, r.cls, logits, top: Enumerable.Range(0, logits.Length).OrderByDescending(i => logits[i]).Take(5).ToArray(),
                        p: ChampionScores.Softmax(logits, zed), sup: ChampionScores.TeamSuppressed(logits, zed, team));
            }).ToList();
            var icons = scored.Where(s => s.cls >= 0).ToList();
            var zeds = icons.Where(s => s.cls == zed).ToList();
            var others = scored.Where(s => s.cls != zed).ToList();
            // what the tracker needs: in a frame with our icon and others, ours scores highest
            var withZed = scored.GroupBy(s => s.file).Where(g => g.Count() > 1 && g.Any(s => s.cls == zed)).ToList();
            int rankP = withZed.Count(g => g.MaxBy(s => s.p).cls == zed), rankSup = withZed.Count(g => g.MaxBy(s => s.sup).cls == zed);

            output.WriteLine($"{name,-26} top1 {Pct(icons.Count(s => s.top[0] == s.cls), icons.Count)}  top5 {Pct(icons.Count(s => s.top.Contains(s.cls)), icons.Count)}  " +
                             $"among-5-allies {Pct(icons.Count(s => team.MaxBy(i => s.logits[i]) == s.cls), icons.Count)}  " +
                             $"| Zed: p(Zed) mean {zeds.Average(s => s.p):F3}, top1 {Pct(zeds.Count(s => s.top[0] == zed), zeds.Count)}, among-allies {Pct(zeds.Count(s => team.MaxBy(i => s.logits[i]) == zed), zeds.Count)}  " +
                             $"raw>=0.2 {Pct(zeds.Count(s => s.p >= 0.2f), zeds.Count)}, raw>=0.3 {Pct(zeds.Count(s => s.p >= 0.3f), zeds.Count)}  " +
                             $"| others p(Zed) mean {others.Average(s => s.p):F4}, max {others.Max(s => s.p):F3}  " +
                             $"| our icon best of its frame ({withZed.Count}): p {Pct(rankP, withZed.Count)}, team-suppressed {Pct(rankSup, withZed.Count)}");
            if (name.StartsWith("ours") || name.StartsWith("bilinear ("))
                foreach (var g in icons.GroupBy(s => s.cls))
                    output.WriteLine($"    {labels[g.Key],-13} top1 {Pct(g.Count(s => s.top[0] == g.Key), g.Count())}  among-allies {Pct(g.Count(s => team.MaxBy(i => s.logits[i]) == g.Key), g.Count())}  " +
                                     $"read as: {string.Join(", ", g.GroupBy(s => labels[s.top[0]]).OrderByDescending(x => x.Count()).Take(4).Select(x => $"{x.Key} {x.Count()}"))}");
        }
    }

    private static string Pct(int n, int of) => $"{100.0 * n / Math.Max(1, of),5:F1}%";

    private void WriteTodo(string dir)
    {
        var lines = new List<string> { "file,cx,cy,champion" };
        foreach (var f in Directory.GetFiles(Path.Combine(dir, "minimap"), "*.png").Order().Where((_, i) => i % 20 == 0))
        {
            var (rgba, w, h) = PngReader.Read(f);
            foreach (var b in MinimapDetector.FindIcons(rgba, w, h, MinimapDetector.IconDiamFor(w)).Where(b => b.Teal))
                lines.Add(FormattableString.Invariant($"minimap/{Path.GetFileName(f)},{b.Cx:F1},{b.Cy:F1},"));
        }
        File.WriteAllLines(Path.Combine(dir, "labels.todo.csv"), lines);
        output.WriteLine($"no labels: wrote {lines.Count - 1} icons to labels.todo.csv");
    }

    // bilinear: the shipped ChampionScores.Crop; otherwise MinimapTracker.ScoreBlob's nearest-pixel crop, as it was
    private static DenseTensor<float> Crop(byte[] px, int w, int h, float cx, float cy, float sideF, bool bilinear)
    {
        int side = Math.Min(Math.Max(4, (int)MathF.Round(sideF)), Math.Min(w, h));
        if (bilinear) return new DenseTensor<float>(ChampionScores.Crop(px, w, h, cx, cy, side), new[] { 1, 3, 32, 32 });
        int x0 = Math.Clamp((int)MathF.Round(cx - side / 2f), 0, w - side);
        int y0 = Math.Clamp((int)MathF.Round(cy - side / 2f), 0, h - side);
        var t = new DenseTensor<float>(new[] { 1, 3, 32, 32 });
        for (int ty = 0; ty < 32; ty++)
        for (int tx = 0; tx < 32; tx++)
        for (int c = 0; c < 3; c++)
            t[0, c, ty, tx] = px[((y0 + (int)(ty / 31f * (side - 1))) * w + x0 + (int)(tx / 31f * (side - 1))) * 4 + c] / 255f;
        return t;
    }

    private static float[] Logits(InferenceSession s, DenseTensor<float> t)
    {
        using var r = s.Run(new[] { NamedOnnxValue.CreateFromTensor("input", t) });
        return r.First().AsEnumerable<float>().ToArray();
    }
}
