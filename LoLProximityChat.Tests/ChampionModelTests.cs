using System.Text.Json;
using LoLProximityChat.Core.Services;
using Microsoft.ML.OnnxRuntime;

// The shipped model files (LoLProxChat's models/, see LoLProximityChat.App/Core/Models/MODEL.md).
public class ChampionModelTests
{
    private static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "Models");

    private static Dictionary<int, string> Labels()
        => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Dir, "champion_labels.json")))!
            .ToDictionary(kv => int.Parse(kv.Key), kv => kv.Value);

    // Live API championName (localized) + rawChampionName, as GameSessionViewModel passes them
    [Theory]
    [InlineData("Wukong", "game_character_displayname_MonkeyKing", "Wukong")]
    [InlineData("Nunu et Willump", "game_character_displayname_Nunu", "Nunu _ Willump")]
    [InlineData("Kai'Sa", "game_character_displayname_Kaisa", "Kai'Sa")]
    [InlineData("Dr. Mundo", "game_character_displayname_DrMundo", "Dr_ Mundo")]
    [InlineData("Maître Yi", "game_character_displayname_MasterYi", "Master Yi")]
    public void Real_labels_resolve_live_api_names(string champion, string raw, string label)
    {
        var labels = Labels();
        var idx = ChampionLabels.FindIndex(labels, champion, raw);
        Assert.True(idx >= 0, $"{champion} not found");
        Assert.Equal(label, labels[idx]);
    }

    [Fact]
    public void Model_takes_rgb_32x32_and_emits_one_logit_per_label()
    {
        using var session = new InferenceSession(Path.Combine(Dir, "champion_classifier.onnx"));
        // MinimapTracker.ScoreBlob feeds "input" [1,3,32,32] and reads the first output
        var input = session.InputMetadata["input"].Dimensions;
        Assert.Equal(new[] { 3, 32, 32 }, input[1..]);
        var output = session.OutputMetadata.Values.First().Dimensions;
        Assert.Equal(Labels().Count, output[^1]);
    }
}
