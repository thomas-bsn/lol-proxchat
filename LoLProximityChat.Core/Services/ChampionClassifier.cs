using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace LoLProximityChat.Core.Services
{
    // The model's probability that an icon is our champion. Windows-free so the capture replay runs it on Linux (#39).
    public static class ChampionClassifier
    {
        // One icon's square centred on the icon (LoLProxChat iconCropBox), resampled bilinearly (ChampionScores.Crop).
        // `team`: our teammates' class indices, to lower icons the model reads as one of them (teamSuppressedProbs).
        public static float Score(InferenceSession session, int classIndex, byte[] pixels, int w, int h, MinimapDetector.Blob b,
                                  IReadOnlyCollection<int>? team = null)
        {
            var input = ChampionScores.Crop(pixels, w, h, b.Cx, b.Cy, MinimapDetector.IconDiamFor(w));
            var tensor = new DenseTensor<float>(input, new[] { 1, 3, ChampionScores.Side, ChampionScores.Side });
            using var results = session.Run(new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor("input", tensor) });
            var logits = results.First().AsEnumerable<float>().ToArray();
            return team is { Count: > 0 } ? ChampionScores.TeamSuppressed(logits, classIndex, team) : ChampionScores.Softmax(logits, classIndex);
        }
    }
}
