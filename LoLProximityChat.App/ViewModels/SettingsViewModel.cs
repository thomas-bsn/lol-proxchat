using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LoLProximityChat.Core.Models;

namespace LoLProximityChat.App.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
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
