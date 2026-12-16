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

        // Custom title bar: drag to move, double click to maximize
        private void OnTitleBarPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2 && CanResize)
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else
                BeginMoveDrag(e);
        }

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
            _diagnostics.Show(this); // owned: stays in front of the main window and comes back with it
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

        private bool _restart;

        private void OnRestart(object? sender, RoutedEventArgs e)
        {
            _restart = true;
            Close(); // OnClosed resets the volumes first, then starts the new instance
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            // friends get their volume back before we exit; off the UI thread so Wait() can't deadlock
            Task.Run(_vm.Session.ResetDiscordVolumesAsync).Wait(TimeSpan.FromSeconds(2));
            _ = _vm.DisposeAsync().AsTask(); // fire and forget, no Wait()
            if (_restart)
            {
                var exe = Environment.ProcessPath!;
                // started as `dotnet RiftVoice.dll`: the host needs the dll again
                var args = Path.GetFileNameWithoutExtension(exe) == "dotnet" ? $"\"{typeof(Program).Assembly.Location}\"" : "";
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false });
            }
            Environment.Exit(0); // kill the poller/tracker threads now
        }
    }
}
