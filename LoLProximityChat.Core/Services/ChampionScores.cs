namespace LoLProximityChat.Core.Services
{
    // The classifier's logits for one icon → the score that it is our champion. Windows-free, for the tests.
    public static class ChampionScores
    {
        public const int Side = 32;

        /// <summary>The model's input for the icon centred on (cx, cy): planar RGB/255, [3, 32, 32]. A square of
        /// <paramref name="side"/> px kept inside the frame, resampled bilinearly as LoLProxChat's canvas drawImage does
        /// (champion-classifier.ts scoreBlobsForLocalChampion, tracking-helpers.ts iconCropBox, commit f78993a):
        /// on our captures that reads the right champion 65 % of the time against 58 % for nearest-pixel (#52).</summary>
        public static float[] Crop(byte[] rgba, int w, int h, float cx, float cy, int side)
        {
            side = Math.Min(Math.Max(4, side), Math.Min(w, h));
            int x0 = Math.Clamp((int)MathF.Round(cx - side / 2f), 0, w - side);
            int y0 = Math.Clamp((int)MathF.Round(cy - side / 2f), 0, h - side);
            float k = side / (float)Side;
            var t = new float[3 * Side * Side];
            for (int ty = 0; ty < Side; ty++)
            for (int tx = 0; tx < Side; tx++)
            {
                // pixel centres map onto pixel centres; clamped at the box's edge
                float x = Math.Clamp(x0 + (tx + 0.5f) * k - 0.5f, x0, x0 + side - 1);
                float y = Math.Clamp(y0 + (ty + 0.5f) * k - 0.5f, y0, y0 + side - 1);
                int xa = (int)x, ya = (int)y, xb = Math.Min(xa + 1, w - 1), yb = Math.Min(ya + 1, h - 1);
                float fx = x - xa, fy = y - ya;
                for (int c = 0; c < 3; c++)
                {
                    float P(int px, int py) => rgba[(py * w + px) * 4 + c];
                    t[(c * Side + ty) * Side + tx] =
                        ((P(xa, ya) * (1 - fx) + P(xb, ya) * fx) * (1 - fy) + (P(xa, yb) * (1 - fx) + P(xb, yb) * fx) * fy) / 255f;
                }
            }
            return t;
        }

        /// <summary>Softmax probability of class <paramref name="local"/> over all labels.</summary>
        public static float Softmax(float[] logits, int local)
        {
            float max = logits.Max(), sum = 0;
            foreach (var l in logits) sum += MathF.Exp(l - max);
            return MathF.Exp(logits[local] - max) / sum;
        }

        /// <summary>Softmax times p_local / p_best over our team's classes only: an icon the model reads as a
        /// teammate's champion drops towards 0, ours is untouched; it only ever lowers a score.
        /// Ported from LoLProxChat (danthi123, AGPL-3.0) src/services/champion-classifier.ts teamSuppressedProbs,
        /// commit f78993a. <paramref name="team"/> may hold -1 (unresolved) or omit <paramref name="local"/>.</summary>
        public static float TeamSuppressed(float[] logits, int local, IEnumerable<int> team)
        {
            float best = team.Where(i => i >= 0 && i < logits.Length).Select(i => logits[i]).Append(logits[local]).Max();
            return Softmax(logits, local) * MathF.Exp(logits[local] - best);
        }
    }
}
