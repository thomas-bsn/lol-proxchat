using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;

namespace LoLProximityChat.App.Views
{
    public partial class CalibrationOverlay : Window
    {
        public CalibrationOverlay() => AvaloniaXamlLoader.Load(this);

        private void OnClose(object? sender, RoutedEventArgs e) => Close();
    }
}
