using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace LoLProximityChat.App.Views
{
    public partial class DiagnosticsWindow : Window
    {
        public DiagnosticsWindow() => AvaloniaXamlLoader.Load(this);

        // Custom title bar: drag to move, double click to maximize
        private void OnTitleBarPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2 && CanResize)
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else
                BeginMoveDrag(e);
        }
    }
}
