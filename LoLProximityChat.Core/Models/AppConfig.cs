using System.Text.Json;
using System.Text.Json.Serialization;
using LoLProximityChat.Core.Services;
using LoLProximityChat.Core.Voice;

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
        // Audio (#46, #47). Device ids are WASAPI endpoint ids (MMDevice.ID), null = Windows' default device.
        public string?   MicDeviceId     { get; set; }
        public string?   SpeakerDeviceId { get; set; }
        public TalkMode? VoiceMode       { get; set; } // null until the first launch screen saves it
        public float     InputGain       { get; set; } = 1; // 0..2
        public float     OutputVolume    { get; set; } = 1; // 0..2
        public bool      Monitor         { get; set; }       // hear yourself
        public bool      VoiceProcessing { get; set; } = true; // Windows' noise suppression / echo cancellation
        public float     VoiceThreshold  { get; set; } = 0.4f; // voice activity, on the level bar's 0..1 scale
        public int       VoiceHoldMs     { get; set; } = 300;  // voice activity, delay before the mic closes
        public Hotkey?   PushToTalk      { get; set; } // null = Hotkeys' default (V)
        public Hotkey?   MuteKey         { get; set; } // null = Ctrl+M
        public Hotkey?   DeafenKey       { get; set; } // null = Ctrl+D
        // Before #47: push-to-talk as a key name ("V"). Load turns it into PushToTalk, Save drops it.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PushToTalkKey { get; set; }
        public string Language        { get; set; } = AppLanguage.Default; // UI language: "en" or "fr"
        public bool   RecordCaptures  { get; set; } = DevBuild; // Settings > Record the minimap: CaptureRecorder (#39)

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
                    config.PushToTalk ??= Hotkey.FromName(config.PushToTalkKey);
                    config.PushToTalkKey = null;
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