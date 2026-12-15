using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.App.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
        [ObservableProperty] private string _minimapStatus = DescribeMinimap();
        public void RefreshMinimap() => MinimapStatus = DescribeMinimap();

        private static string DescribeMinimap()
            => AppConfig.Load().MinimapManual ? "Calibrated by hand"
             : MinimapLayout.Load() is { } found ? $"From League: {found.Describe()}"
             : $"League settings not found, using {MinimapLayout.Default.Describe()}";

        [ObservableProperty] private string _serverUrl = AppConfig.Load().ServerUrl;
        [ObservableProperty] private string _serverStatus = "";
        [ObservableProperty] private bool _restoreVolumes = AppConfig.Load().RestoreVolumes;

        partial void OnRestoreVolumesChanged(bool value)
        {
            var config = AppConfig.Load();
            config.RestoreVolumes = value;
            config.Save();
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
