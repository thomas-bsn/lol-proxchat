using System.Windows;
using LoLProximityChat.WPF.ViewModels;

namespace LoLProximityChat.WPF.Views
{
    public partial class MainWindow : Window
    {
        private readonly System.Windows.Threading.DispatcherTimer _diagTimer = new() { Interval = TimeSpan.FromSeconds(1) };

        public MainWindow()
        {
            InitializeComponent();
            _diagTimer.Tick += (_, _) => (DataContext as MainViewModel)?.RefreshDiagnostic();
        }

        private void OnDiagnosticExpanded(object sender, RoutedEventArgs e)
        {
            (DataContext as MainViewModel)?.RefreshDiagnostic();
            _diagTimer.Start();
        }

        private void OnDiagnosticCollapsed(object sender, RoutedEventArgs e) => _diagTimer.Stop();

        private void OnOpenCalibration(object sender, RoutedEventArgs e)
        {
            var overlay = new CalibrationOverlay();
            var lolProcess = System.Diagnostics.Process
                .GetProcessesByName("League of Legends")
                .FirstOrDefault();
            if (lolProcess != null)
            {
                var screen = System.Windows.Forms.Screen.FromHandle(lolProcess.MainWindowHandle);
                overlay.Left = screen.Bounds.Left;
                overlay.Top  = screen.Bounds.Top;
            }
            overlay.Show();
        }

        private void OnOpenAudio(object sender, RoutedEventArgs e)
            => new AudioWindow((DataContext as MainViewModel)!.Audio).Show();

        private void OnToggleMute(object sender, RoutedEventArgs e)
            => (DataContext as MainViewModel)?.Audio.ToggleMicMute();

        private void OnToggleTestMode(object sender, RoutedEventArgs e)
            => (DataContext as MainViewModel)?.ToggleTestMode();

        private void OnReconnect(object sender, RoutedEventArgs e)
            => (DataContext as MainViewModel)?.Reconnect();

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            if (DataContext is MainViewModel vm)
                _ = vm.DisposeAsync().AsTask(); // fire and forget, pas de Wait()
            Environment.Exit(0); // force kill immédiat
        }
    }
}