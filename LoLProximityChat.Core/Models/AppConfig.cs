using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.Core.Models
{
    public class AppConfig
    {
        public int    MinimapX         { get; set; }
        public int    MinimapY         { get; set; }
        public int    MinimapSize      { get; set; }
        public bool   MinimapManual    { get; set; } // Recalibrate saved: X/Y/Size win over League's settings
        public const string CommunityServerUrl = "https://riftvoice.thomas-forge.dev";
#if DEBUG
        public const bool DevBuild = true;  // dotnet run: test mode and Settings > Server are available
#else
        public const bool DevBuild = false; // community build (dotnet publish -c Release): neither of them
#endif
#if DEBUG
        public string ServerUrl        { get; set; } = "http://localhost:5128"; // dev build: your own server, editable in Settings
#else
        // community build: always the NAS, whatever an older config.json says
        [JsonIgnore] public string ServerUrl { get => CommunityServerUrl; set { } }
#endif
        // Linked Discord account's token ("" = not linked), stored encrypted for the current Windows user (DPAPI)
        public string DiscordTokenProtected { get; set; } = "";
        [JsonIgnore]
        public string DiscordAccessToken
        {
            get
            {
                if (DiscordTokenProtected == "") return "";
                try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(DiscordTokenProtected), null, DataProtectionScope.CurrentUser)); }
                catch (Exception ex) when (ex is CryptographicException or FormatException) { return ""; } // other user or machine: link again
            }
            set => DiscordTokenProtected = value == "" ? ""
                : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
        }
        public string DiscordClientId { get; set; } = "989513523359006800";
        public bool   RestoreVolumes  { get; set; } = true; // after a game, give friends back their own Discord volume
        public string Language        { get; set; } = AppLanguage.Default; // UI language: "en" or "fr"

        private static readonly string ConfigPath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "LoLProximityChat", "config.json");

        public static AppConfig Load()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var json = File.ReadAllText(ConfigPath);
                    var config = JsonSerializer.Deserialize<AppConfig>(json) ?? Default();
                    // saved before #22 (no MinimapManual): a region other than the default was calibrated by hand, keep it
                    if (!json.Contains("\"MinimapManual\""))
                    {
                        var d = Default();
                        config.MinimapManual = (config.MinimapX, config.MinimapY, config.MinimapSize) != (d.MinimapX, d.MinimapY, d.MinimapSize);
                    }
                    return config;
                }
            }
            catch { }
            return Default();
        }

        public void Save()
        {
            var dir = Path.GetDirectoryName(ConfigPath)!;
            Directory.CreateDirectory(dir);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this));
        }

        // shortcut: windowed mode counts the title bar as game area, Recalibrate fixes it; use the client rect if users hit it
        public (int X, int Y, int Size) MinimapRegion()
        {
            if (MinimapManual) return (MinimapX, MinimapY, MinimapSize);
            var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            var w = MinimapTracker.FindLoLWindowRect() ?? (screen.X, screen.Y, screen.Width, screen.Height);
            return (MinimapLayout.Load() ?? MinimapLayout.Default).Region(w.X, w.Y, w.W, w.H);
        }

        public static AppConfig Default()
        {
            var screenW = (int)System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Width;
            var screenH = (int)System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Height;
            var size    = (int)(screenH * 0.1525);
            return new AppConfig
            {
                MinimapX    = screenW - size - 4,
                MinimapY    = screenH - size - 4,
                MinimapSize = size
            };
        }
    }
}