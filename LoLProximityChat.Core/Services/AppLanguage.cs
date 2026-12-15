namespace LoLProximityChat.Core.Services
{
    // UI language codes saved in AppConfig.Language
    public static class AppLanguage
    {
        public const string Default = "en";
        public static readonly string[] All = ["en", "fr"];

        public static string Normalize(string? code) => All.Contains(code) ? code! : Default;
    }
}
