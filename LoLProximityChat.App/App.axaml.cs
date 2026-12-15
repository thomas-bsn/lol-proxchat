using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LoLProximityChat.App.Localization;
using LoLProximityChat.App.Views;
using LoLProximityChat.Core.Models;

namespace LoLProximityChat.App
{
    public partial class App : Application
    {
        public override void Initialize()
        {
            Loc.SetLanguage(AppConfig.Load().Language);
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.MainWindow = new MainWindow();
            base.OnFrameworkInitializationCompleted();
        }
    }
}
