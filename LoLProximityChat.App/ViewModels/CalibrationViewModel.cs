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
            (MinimapX, MinimapY, MinimapSize) = _config.MinimapRegion();
        }

        [RelayCommand]
        private void Save()
        {
            _config.MinimapX    = MinimapX;
            _config.MinimapY    = MinimapY;
            _config.MinimapSize = MinimapSize;
            _config.MinimapManual = true;
            _config.Save();
            StatusText = "Saved. Applies from the next game.";
        }

        [RelayCommand]
        private void Reset()
        {
            _config.MinimapManual = false;
            _config.Save();
            (MinimapX, MinimapY, MinimapSize) = _config.MinimapRegion();
            StatusText = "Back to League's minimap settings";
        }
    }
}
