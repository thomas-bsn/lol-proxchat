using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LoLProximityChat.App.Localization;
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
        // shortcut: these two keep the old language if it changes while the overlay is open (rare); subscribe to Loc.Changed if it matters
        private string _statusKey = "";
        public string StatusText => _statusKey == "" ? "" : Loc.T(_statusKey);

        public string PositionLabel => Loc.T("CalibrationPosition", MinimapX, MinimapY, MinimapSize);

        public CalibrationViewModel()
        {
            (MinimapX, MinimapY, MinimapSize) = _config.MinimapRegion();
        }

        private void SetStatus(string key)
        {
            _statusKey = key;
            OnPropertyChanged(nameof(StatusText));
        }

        [RelayCommand]
        private void Save()
        {
            _config.MinimapX    = MinimapX;
            _config.MinimapY    = MinimapY;
            _config.MinimapSize = MinimapSize;
            _config.MinimapManual = true;
            _config.Save();
            SetStatus("CalibrationSaved");
        }

        [RelayCommand]
        private void Reset()
        {
            _config.MinimapManual = false;
            _config.Save();
            (MinimapX, MinimapY, MinimapSize) = _config.MinimapRegion();
            SetStatus("CalibrationReset");
        }
    }
}
