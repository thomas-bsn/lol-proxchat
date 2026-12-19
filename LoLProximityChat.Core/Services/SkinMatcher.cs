using System.Text.RegularExpressions;

namespace LoLProximityChat.Core.Services
{
    // Whose own-team minimap icon this is, by correlating it with the exact icon each teammate wears this game (#39).
    // Port of LoLProxChat src/services/skin-matcher.ts (commit f78993a): the classifier tells 173 champions apart and
    // misreads some skins (our Zed skin 29 reads as Jhin); "which of my 2-4 teammates is this" is a much easier question.
    // Windows-free: the download and cache are in SkinIcons.
    public static class SkinMatcher
    {
        // One player's templates: every icon of the skin they wear, at each zoom
        public sealed record TemplateSet(string Id, float[][] Vecs);

        public const int MatchSize = 32;               // side both icons and crops are compared at
        private const double InnerFraction = 0.36;     // only the portrait: the ring is team-coloured
        public const float MatchMinScore = 0.6f, MatchMinMargin = 0.2f;
        private const float IconBackdrop = 30;         // transparent icon corners are composited onto this
        private static readonly double[] TemplateZooms = [0.8, 0.9, 1.0]; // the minimap shows a bit less than the icon
        private static readonly double[] CropScales = [0.95, 1.05, 1.15];
        private static readonly int[] CoarseShifts = [-2, 0, 2];
        private const int MaxShift = 2;
        // Below this best coarse score: unsure without refining (refining only errs towards unsure, never a name)
        private const float RefineMin = MatchMinScore - 0.1f;

        private static readonly int[] Inner = Enumerable.Range(0, MatchSize * MatchSize)
            .Where(i => Math.Sqrt(Math.Pow(i % MatchSize - (MatchSize - 1) / 2.0, 2) + Math.Pow(i / MatchSize - (MatchSize - 1) / 2.0, 2))
                        <= MatchSize * InnerFraction).ToArray();

        // The inner circle as a zero-mean unit vector: a dot product of two is their correlation,
        // insensitive to the brightness and contrast the minimap applies
        private static float[] NormalizedInner(float[] rgb)
        {
            var v = new float[Inner.Length * 3];
            double sum = 0;
            for (int i = 0; i < Inner.Length; i++)
            for (int c = 0; c < 3; c++) sum += v[i * 3 + c] = rgb[Inner[i] * 3 + c];
            float mean = (float)(sum / v.Length);
            double norm = 0;
            for (int i = 0; i < v.Length; i++) { v[i] -= mean; norm += v[i] * v[i]; }
            float n = norm > 0 ? (float)Math.Sqrt(norm) : 1;
            for (int i = 0; i < v.Length; i++) v[i] /= n;
            return v;
        }

        private static float Dot(float[] a, float[] b)
        {
            float s = 0;
            for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return s;
        }

        // The square of side `side` centred on (cx, cy) of an RGBA buffer, bilinear to MatchSize² RGB; outside reads `fill`
        private static float[] SampleSquare(float[] data, int w, int h, double cx, double cy, double side, float fill = 0)
        {
            var output = new float[MatchSize * MatchSize * 3];
            double step = side / MatchSize, x0 = cx - side / 2, y0 = cy - side / 2;
            int At(int x, int y) => x < 0 || y < 0 || x >= w || y >= h ? -1 : (y * w + x) * 4;
            for (int j = 0; j < MatchSize; j++)
            {
                double sy = y0 + (j + 0.5) * step - 0.5;
                int yA = (int)Math.Floor(sy);
                float fy = (float)(sy - yA);
                for (int i = 0; i < MatchSize; i++)
                {
                    double sx = x0 + (i + 0.5) * step - 0.5;
                    int xA = (int)Math.Floor(sx);
                    float fx = (float)(sx - xA);
                    int p00 = At(xA, yA), p10 = At(xA + 1, yA), p01 = At(xA, yA + 1), p11 = At(xA + 1, yA + 1);
                    float w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
                    int o = (j * MatchSize + i) * 3;
                    for (int c = 0; c < 3; c++)
                        output[o + c] = (p00 < 0 ? fill : data[p00 + c]) * w00 + (p10 < 0 ? fill : data[p10 + c]) * w10
                                      + (p01 < 0 ? fill : data[p01 + c]) * w01 + (p11 < 0 ? fill : data[p11 + c]) * w11;
                }
            }
            return output;
        }

        // Template vectors for one icon image (RGBA, any size): corners onto a dark backdrop, then each zoom
        public static float[][] IconTemplates(byte[] rgba, int w, int h)
        {
            var src = new float[w * h * 4];
            for (int i = 0; i < w * h; i++)
            {
                float a = rgba[i * 4 + 3] / 255f;
                for (int c = 0; c < 3; c++) src[i * 4 + c] = rgba[i * 4 + c] * a + IconBackdrop * (1 - a);
                src[i * 4 + 3] = 255;
            }
            int side = Math.Min(w, h);
            // halve first, the way a mip chain would: 128 px straight to 32 through bilinear aliases
            while (Math.Min(w, h) >= MatchSize * 4)
            {
                int hw = w / 2, hh = h / 2;
                var half = new float[hw * hh * 4];
                for (int y = 0; y < hh; y++)
                for (int x = 0; x < hw; x++)
                for (int c = 0; c < 4; c++)
                    half[(y * hw + x) * 4 + c] = (src[(2 * y * w + 2 * x) * 4 + c] + src[(2 * y * w + 2 * x + 1) * 4 + c]
                        + src[((2 * y + 1) * w + 2 * x) * 4 + c] + src[((2 * y + 1) * w + 2 * x + 1) * 4 + c]) / 4;
                (src, w, h) = (half, hw, hh);
            }
            double scale = (double)Math.Min(w, h) / side;
            return TemplateZooms.Select(z => NormalizedInner(SampleSquare(src, w, h, w / 2.0, h / 2.0, side * scale * z, IconBackdrop))).ToArray();
        }

        // Best correlation per player for the icon near (cx, cy), searching a few crop sizes and centre offsets
        // (coarse, then a pixel around each player's best spot), highest first
        public static List<(string Id, float Score)> MatchIcon(byte[] rgba, int w, int h, float cx, float cy, int iconDiam,
                                                               IReadOnlyList<TemplateSet> sets)
        {
            // the neighbourhood as floats, once: outside the frame reads 0, as SampleSquare's fill
            int r = (int)Math.Ceiling(iconDiam * CropScales[^1] / 2) + MaxShift + 2, x0 = (int)cx - r, y0 = (int)cy - r, side = 2 * r + 1;
            var patch = new float[side * side * 4];
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                if (x0 + x >= 0 && y0 + y >= 0 && x0 + x < w && y0 + y < h)
                    for (int c = 0; c < 3; c++) patch[(y * side + x) * 4 + c] = rgba[((y0 + y) * w + x0 + x) * 4 + c];
            var best = sets.Select(_ => float.NegativeInfinity).ToArray();
            var where = new (double k, int dx, int dy)[sets.Count];
            var tried = new HashSet<(double, int, int)>();
            void TryAt(double k, int dx, int dy)
            {
                if (!tried.Add((k, dx, dy))) return;
                var v = NormalizedInner(SampleSquare(patch, side, side, cx - x0 + dx, cy - y0 + dy, iconDiam * k));
                for (int si = 0; si < sets.Count; si++)
                    foreach (var t in sets[si].Vecs)
                    {
                        float s = Dot(v, t);
                        if (s > best[si]) { best[si] = s; where[si] = (k, dx, dy); }
                    }
            }
            foreach (var k in CropScales) foreach (var dy in CoarseShifts) foreach (var dx in CoarseShifts) TryAt(k, dx, dy);
            if (best.Length > 0 && best.Max() >= RefineMin)
            {
                var seeds = where.ToArray(); // fixed before refining, or the search walks outwards
                foreach (var (k, dx, dy) in seeds)
                    for (int ddy = -1; ddy <= 1; ddy++)
                    for (int ddx = -1; ddx <= 1; ddx++)
                        TryAt(k, Math.Clamp(dx + ddx, -MaxShift, MaxShift), Math.Clamp(dy + ddy, -MaxShift, MaxShift));
            }
            return sets.Select((s, i) => (s.Id, best[i])).OrderByDescending(r => r.Item2).ToList();
        }

        // Whose icon this is when the match is clear (good enough and well ahead of the runner-up), else null
        public static string? WhoseIcon(byte[] rgba, int w, int h, float cx, float cy, int iconDiam, IReadOnlyList<TemplateSet> sets)
        {
            var ranked = MatchIcon(rgba, w, h, cx, cy, iconDiam, sets);
            if (ranked.Count == 0 || ranked[0].Score < MatchMinScore) return null;
            float margin = ranked[0].Score - (ranked.Count > 1 ? ranked[1].Score : 0);
            return margin >= MatchMinMargin ? ranked[0].Id : null;
        }

        // ── Which icon files show a skin ───────────────────────────────────

        // Base icons still named after the champion's codename (or misspelt)
        private static readonly Dictionary<string, string> LegacyBaseNames = new()
        {
            ["anivia"] = "cryophoenix", ["blitzcrank"] = "steamgolem", ["chogath"] = "greenterror", ["orianna"] = "oriana",
            ["rammus"] = "armordillo", ["shaco"] = "jester", ["zilean"] = "chronokeeper",
        };
        // <alias>_<name>_circle.png files that are ability icons, not forms
        private static readonly HashSet<string> NotForms = ["certaindeath", "whirlingdeath", "trueshotbarrage"];
        private static readonly Regex CircleFile =
            new(@"(?<![a-z0-9_])([a-z0-9_]+?)_circle(?:_(\d+))?((?:_[a-z0-9]+)*)\.png", RegexOptions.IgnoreCase);

        // The minimap icon files for `skinId` in a champion's Community Dragon hud/ listing (his iconFilesForSkin):
        // per form (kayn_ass_..., quinnvalor_...), the highest skin number at or below skinId (a chroma wears its
        // parent's), plus the form's base icon when the skin has no icon of its own (Zed skin 29 is drawn with the base).
        public static string[] IconFilesForSkin(string listing, string alias, int skinId)
        {
            var a = Regex.Replace(alias.ToLowerInvariant(), "[^a-z0-9]", "");
            LegacyBaseNames.TryGetValue(a, out var legacy);
            var forms = new Dictionary<string, Dictionary<int, SortedSet<string>>>();
            foreach (Match m in CircleFile.Matches(listing))
            {
                var prefix = m.Groups[1].Value.ToLowerInvariant();
                string form;
                if (prefix == legacy) form = "";
                else if (prefix.StartsWith(a))
                {
                    form = prefix[a.Length..].TrimStart('_');
                    if (form == "rework") form = "";
                    if (NotForms.Contains(form)) continue;
                }
                else continue;
                int n = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
                if (!forms.TryGetValue(form, out var byNum)) forms[form] = byNum = new();
                if (!byNum.TryGetValue(n, out var files)) byNum[n] = files = new();
                files.Add(m.Value.ToLowerInvariant());
            }
            var result = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var byNum in forms.Values)
            {
                int pick = byNum.Keys.Where(n => n <= skinId).DefaultIfEmpty(-1).Max();
                if (pick >= 0) result.UnionWith(byNum[pick]);
                if (pick != skinId && pick != 0 && byNum.TryGetValue(0, out var b)) result.UnionWith(b);
            }
            return result.ToArray();
        }

        // Community Dragon's folder name: the rawChampionName suffix (Wukong is MonkeyKing), else the display name
        public static string ChampionAlias(string rawChampionName, string championName)
        {
            const string prefix = "game_character_displayname_";
            var name = rawChampionName.StartsWith(prefix) ? rawChampionName[prefix.Length..] : championName;
            return Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]", "");
        }
    }

    // Folds the skin match into the classifier's raw scores (his SkinAwareScorer): an icon clearly ours scores at least
    // SelfRaw (clears every raw gate of the detector), one clearly a teammate's 0, an unsure one keeps the model's score.
    // Matches only with icons for the whole team: with one missing, that player's icon could pass for ours.
    public sealed class SkinAwareScorer
    {
        public const float SelfRaw = 0.95f;
        private readonly string _selfId;
        private readonly IReadOnlyList<SkinMatcher.TemplateSet> _sets;
        public bool Matching => _sets.Count > 0;
        public (int Self, int Teammate, int Unsure) Tally;

        // enemies: players on the other side. Alone on our team, matching only in a genuine 1v1 (or alone): facing a
        // bigger side the roster is more likely half-loaded, and with one template set any icon over the floor passes.
        public SkinAwareScorer(string selfId, IReadOnlyList<string> teamIds, IReadOnlyList<SkinMatcher.TemplateSet> sets, int enemies = int.MaxValue)
        {
            _selfId = selfId;
            var have = sets.Where(s => s.Vecs.Length > 0).Select(s => s.Id).ToHashSet();
            bool complete = (teamIds.Count >= 2 || enemies <= 1) && teamIds.Contains(selfId) && teamIds.Distinct().Count() == teamIds.Count
                            && teamIds.All(have.Contains);
            _sets = complete ? sets.Where(s => teamIds.Contains(s.Id)).ToList() : [];
        }

        // nowMs: the detector's clock, for the teammate verdicts' TTL
        public float[] Rescore(byte[] rgba, int w, int h, IReadOnlyList<MinimapDetector.Blob> blobs, float[] model, double nowMs)
        {
            if (!Matching) return model;
            int diam = MinimapDetector.IconDiamFor(w);
            var reach = Math.Max(5f, diam * 0.6f);
            var marks = new List<Mark>();
            var scores = blobs.Select((b, i) =>
            {
                var who = SkinMatcher.WhoseIcon(rgba, w, h, b.Cx, b.Cy, diam, _sets);
                var prev = Nearest(b.Cx, b.Cy, reach);
                if (who == _selfId) { Tally.Self++; return Math.Max(model[i], SelfRaw); }
                if (who != null)
                {
                    Tally.Teammate++;
                    marks.Add(new(b.Cx, b.Cy, (prev?.Runs ?? 0) + 1, nowMs));
                    return 0f;
                }
                Tally.Unsure++;
                if (prev is { } p && nowMs - p.LastMs <= VerdictTtlMs) marks.Add(p with { X = b.Cx, Y = b.Cy }); // kept, not added to
                return model[i];
            }).ToArray();
            (_marks, _reach) = (marks, reach);
            return scores;
        }

        // Icons the match keeps calling a teammate's (tracking-helpers.ts TeammateVerdicts, f78993a): the detector
        // never follows them. Picking an icon, one verdict passes it over; leaving a lock takes two (one bad crop must not).
        private const int VerdictRuns = 2;
        private const double VerdictTtlMs = 2000;
        private sealed record Mark(float X, float Y, int Runs, double LastMs);
        private List<Mark> _marks = [];
        private float _reach = 5;

        public bool IsTeammate(float x, float y, double nowMs, bool scanning)
            => Nearest(x, y, _reach) is { } m && m.Runs >= (scanning ? 1 : VerdictRuns) && nowMs - m.LastMs <= VerdictTtlMs;

        private Mark? Nearest(float x, float y, float reach)
            => _marks.Select(m => (m, d: MathF.Sqrt((m.X - x) * (m.X - x) + (m.Y - y) * (m.Y - y))))
                     .Where(t => t.d <= reach).OrderBy(t => t.d).Select(t => t.m).FirstOrDefault();
    }
}
