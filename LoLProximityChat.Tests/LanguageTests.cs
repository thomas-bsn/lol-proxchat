using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using LoLProximityChat.Core.Services;

public class LanguageTests
{
    private static string AppDir([CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(here)!, "..", "LoLProximityChat.App");

    private static Dictionary<string, string> Strings(string file)
        => XDocument.Load(Path.Combine(AppDir(), file)).Root!.Elements("data")
            .ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value);

    [Fact]
    public void Every_english_string_has_a_french_one_and_back()
    {
        var en = Strings("Strings.resx").Keys.Order().ToList();
        var fr = Strings("Strings.fr.resx").Keys.Order().ToList();
        Assert.NotEmpty(en);
        Assert.Equal(en, fr);
    }

    [Fact]
    public void No_translation_is_empty()
    {
        Assert.DoesNotContain(Strings("Strings.resx"), kv => kv.Value.Trim() == "");
        Assert.DoesNotContain(Strings("Strings.fr.resx"), kv => kv.Value.Trim() == "");
    }

    // {l:Tr Key} in axaml, Loc.T("Key", ...) in the app, SetStatus("Key") in Discord's status: a typo would show the raw key
    [Fact]
    public void Every_key_used_by_the_app_exists()
    {
        var keys = Strings("Strings.resx").Keys.ToHashSet();
        var used = new[] { AppDir(), Path.Combine(AppDir(), "..", "LoLProximityChat.Core") }
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".axaml") || f.EndsWith(".cs")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\{l:Tr (\w+)\}|(?:Loc\.T|SetStatus)\(""(\w+)""")
                .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value))
            .Distinct().ToList();
        Assert.NotEmpty(used);
        Assert.Empty(used.Where(k => !keys.Contains(k)));
    }

    [Theory]
    [InlineData(null, "en")]
    [InlineData("", "en")]
    [InlineData("de", "en")]
    [InlineData("en", "en")]
    [InlineData("fr", "fr")]
    public void Unknown_or_missing_language_falls_back_to_english(string? saved, string expected)
        => Assert.Equal(expected, AppLanguage.Normalize(saved));

    [Fact]
    public void English_is_the_default()
        => Assert.Equal("en", AppLanguage.Default);
}
