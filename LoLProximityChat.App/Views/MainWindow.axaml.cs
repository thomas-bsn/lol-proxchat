using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using LoLProximityChat.App.ViewModels;

namespace LoLProximityChat.App.Views
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _vm = new();
        private DiagnosticsWindow? _diagnostics;

        public MainWindow()
        {
            AvaloniaXamlLoader.Load(this);
            DataContext = _vm;
        }

        private void OnOpenDiagnostics(object? sender, RoutedEventArgs e)
        {
            if (_diagnostics is null)
            {
                _diagnostics = new DiagnosticsWindow { DataContext = _vm };
                _diagnostics.Closed += (_, _) => _diagnostics = null;
            }
            _diagnostics.Show();
            _diagnostics.Activate();
        }

        // The overlay goes on the screen where League runs (often not the one of this window)
        private void OnRecalibrate(object? sender, RoutedEventArgs e)
        {
            var overlay = new CalibrationOverlay();
            overlay.Closed += (_, _) => _vm.Settings.RefreshMinimap();
            var lol = System.Diagnostics.Process.GetProcessesByName("League of Legends").FirstOrDefault();
            if (lol != null)
            {
                var bounds = System.Windows.Forms.Screen.FromHandle(lol.MainWindowHandle).Bounds;
                overlay.Position = new PixelPoint(bounds.Left, bounds.Top);
            }
            overlay.Show();
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            // friends get their volume back before we exit; off the UI thread so Wait() can't deadlock
            Task.Run(_vm.Session.ResetDiscordVolumesAsync).Wait(TimeSpan.FromSeconds(2));
            _ = _vm.DisposeAsync().AsTask(); // fire and forget, no Wait()
            Environment.Exit(0); // kill the poller/tracker threads now
        }
    }
}
