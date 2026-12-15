using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LoLProximityChat.Core.Models;

namespace LoLProximityChat.App.ViewModels
{
    // Minimap capture area, in screen pixels
    public partial class CalibrationViewModel : ObservableObject
    {
        private readonly AppConfig _config = AppConfig.Load();

        [ObservableProperty, NotifyPropertyChangedFor(nameof(PositionLabel))] private int _minimapX;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(PositionLabel))] private int _minimapY;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(PositionLabel))] private int _minimapSize;
        [ObservableProperty] private string _statusText = "";

        public string PositionLabel => $"X: {MinimapX}  Y: {MinimapY}  Size: {MinimapSize}px";

        public CalibrationViewModel()
        {
            MinimapX    = _config.MinimapX;
            MinimapY    = _config.MinimapY;
            MinimapSize = _config.MinimapSize;
        }

        [RelayCommand]
        private void Save()
        {
            _config.MinimapX    = MinimapX;
            _config.MinimapY    = MinimapY;
            _config.MinimapSize = MinimapSize;
            _config.Save();
            StatusText = "Saved. Restart Rift Voice to apply it.";
        }

        [RelayCommand]
        private void Reset()
        {
            var def     = AppConfig.Default();
            MinimapX    = def.MinimapX;
            MinimapY    = def.MinimapY;
            MinimapSize = def.MinimapSize;
            StatusText  = "Reset to default";
        }
    }
}
