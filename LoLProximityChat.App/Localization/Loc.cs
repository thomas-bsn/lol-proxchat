using System.Globalization;
using System.Resources;
using Avalonia;
using Avalonia.Markup.Xaml;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.App.Localization
{
    // UI strings from Strings.resx (English) / Strings.fr.resx. Logs stay in English and don't go through here.
    public static class Loc
    {
        private static readonly ResourceManager Resources = new("LoLProximityChat.App.Strings", typeof(Loc).Assembly);
        private static CultureInfo _culture = CultureInfo.GetCultureInfo(AppLanguage.Default);

        // UI thread: views and view models re-read their strings
        public static event Action? Changed;

        public static void SetLanguage(string? code)
        {
            _culture = CultureInfo.GetCultureInfo(AppLanguage.Normalize(code));
            Changed?.Invoke();
        }

        public static string T(string key) => Resources.GetString(key, _culture) ?? key;
        public static string T(string key, params object[] args) => string.Format(_culture, T(key), args);
    }

    // Text="{l:Tr …}" in axaml: a one-way binding that follows language changes without a restart
    public class TrExtension(string key) : MarkupExtension
    {
        public override object ProvideValue(IServiceProvider serviceProvider) => new KeyObservable(key).ToBinding();

        private sealed class KeyObservable(string key) : IObservable<string>
        {
            public IDisposable Subscribe(IObserver<string> observer)
            {
                void Push() => observer.OnNext(Loc.T(key));
                Push();
                Loc.Changed += Push;
                return new Unsubscribe(() => Loc.Changed -= Push);
            }
        }

        private sealed class Unsubscribe(Action action) : IDisposable
        {
            public void Dispose() => action();
        }
    }
}
