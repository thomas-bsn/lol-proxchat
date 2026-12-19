using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LoLProximityChat.App.Localization;
using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.App.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
        public SettingsViewModel()
        {
            Loc.Changed += () =>
            {
                RefreshMinimap();
                OnPropertyChanged(nameof(ServerStatus));
            };
        }

        [ObservableProperty] private string _minimapStatus = DescribeMinimap();
        public void RefreshMinimap() => MinimapStatus = DescribeMinimap();

        private static string DescribeMinimap()
            => AppConfig.Load().MinimapManual ? Loc.T("MinimapManual")
             : MinimapLayout.Load() is { } found ? Loc.T("MinimapFromLeague", Describe(found))
             : Loc.T("MinimapNotFound", Describe(MinimapLayout.Default));

        private static string Describe(MinimapLayout layout)
            => Loc.T(layout.Flip ? "MinimapBottomLeft" : "MinimapBottomRight", layout.SliderSize);

        // Index in AppConfig's AppLanguage.All, the order of the Settings combo box
        [ObservableProperty] private int _languageIndex = Array.IndexOf(AppLanguage.All, AppLanguage.Normalize(AppConfig.Load().Language));

        partial void OnLanguageIndexChanged(int value)
        {
            if (value < 0) return;
            var config = AppConfig.Load();
            config.Language = AppLanguage.All[value];
            config.Save();
            Loc.SetLanguage(config.Language);
        }

        // Settings > Record the minimap: read when a game starts (#39)
        [ObservableProperty] private bool _recordCaptures = AppConfig.Load().RecordCaptures;

        partial void OnRecordCapturesChanged(bool value)
        {
            var config = AppConfig.Load();
            config.RecordCaptures = value;
            config.Save();
        }

        [RelayCommand]
        private void OpenCaptures()
        {
            System.IO.Directory.CreateDirectory(CaptureRecorder.Root);
            System.Diagnostics.Process.Start("explorer.exe", $"\"{CaptureRecorder.Root}\"");
        }

        [ObservableProperty] private string _serverUrl = AppConfig.Load().ServerUrl;
        public bool CanChangeServer => AppConfig.DevBuild;
        private string _serverStatusKey = "";
        public string ServerStatus => _serverStatusKey == "" ? "" : Loc.T(_serverStatusKey);

        [RelayCommand]
        private void ChangeServer()
        {
            var config  = AppConfig.Load();
            var changed = config.ServerUrl != ServerUrl;
            config.ServerUrl = ServerUrl;
            config.Save();
            _serverStatusKey = changed ? "ServerSavedRestart" : "ServerSaved";
            OnPropertyChanged(nameof(ServerStatus));
            IsRestartPromptOpen = changed; // the server URL is only read at startup
        }

        // "Restart now?" popup after a server change; Restart itself is in MainWindow (it closes the window)
        [ObservableProperty] private bool _isRestartPromptOpen;

        [RelayCommand]
        private void CloseRestartPrompt() => IsRestartPromptOpen = false;
    }
}
