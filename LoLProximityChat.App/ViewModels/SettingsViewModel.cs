using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.App.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
        // Raised when the Discord account is linked or unlinked (first launch screen depends on it)
        public event Action? Linked;

        // shortcut: the Discord username is typed by hand until #18 links the account in one click
        [ObservableProperty] private string _discordUsername = AppConfig.Load().MyDiscordUsername;
        [ObservableProperty] private string _savedDiscordUsername = AppConfig.Load().MyDiscordUsername;
        public bool IsLinked => SavedDiscordUsername != "";

        partial void OnSavedDiscordUsernameChanged(string value)
        {
            OnPropertyChanged(nameof(IsLinked));
            Linked?.Invoke();
        }

        [ObservableProperty] private string _minimapStatus = DescribeMinimap();
        public void RefreshMinimap() => MinimapStatus = DescribeMinimap();

        private static string DescribeMinimap()
            => AppConfig.Load().MinimapManual ? "Calibrated by hand"
             : MinimapLayout.Load() is { } found ? $"From League: {found.Describe()}"
             : $"League settings not found, using {MinimapLayout.Default.Describe()}";

        [ObservableProperty] private string _serverUrl = AppConfig.Load().ServerUrl;
        [ObservableProperty] private string _serverStatus = "";

        [RelayCommand]
        private void SaveDiscord()
        {
            var config = AppConfig.Load();
            config.MyDiscordUsername = DiscordUsername.Trim();
            config.Save();
            SavedDiscordUsername = config.MyDiscordUsername;
        }

        [RelayCommand]
        private void Unlink()
        {
            DiscordUsername = "";
            SaveDiscord();
        }

        [RelayCommand]
        private void ChangeServer()
        {
            var config  = AppConfig.Load();
            var changed = config.ServerUrl != ServerUrl;
            config.ServerUrl = ServerUrl;
            config.Save();
            ServerStatus = changed ? "Saved. Restart Rift Voice to use the new server." : "Saved.";
        }
    }
}
