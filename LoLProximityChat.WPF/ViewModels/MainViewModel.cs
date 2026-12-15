using System.ComponentModel;
using System.Runtime.CompilerServices;
using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.WPF.ViewModels
{
    public class MainViewModel : INotifyPropertyChanged, IAsyncDisposable
    {
        private readonly LiveApiPoller _poller  = new();
        private readonly SignalRClient _signalR = new(AppConfig.Load().ServerUrl);

        public AudioViewModel       Audio      { get; } = new();
        public PlayerListViewModel  PlayerList { get; } = new();
        public GameSessionViewModel Session    { get; private set; } = null!;

        // NOUVEAU — exposé pour AudioWindow
        public string LocalPlayerName => Session?.LocalPlayerName ?? "";

        public float MasterVolume
        {
            get => Audio.MasterVolume;
            set => Audio.MasterVolume = value;
        }
        public int MasterVolumePercent => Audio.MasterVolumePercent;

        private bool _isReconnecting;
        public bool IsReconnecting
        {
            get => _isReconnecting;
            set { _isReconnecting = value; OnPropertyChanged(); OnPropertyChanged(nameof(ReconnectText)); }
        }
        public string ReconnectText => _isReconnecting ? "Connexion..." : "↺ Reconnecter";

        public async void Reconnect()
        {
            if (IsReconnecting) return;
            IsReconnecting = true;
            await Session.ReconnectAsync();
            IsReconnecting = false;
            OnPropertyChanged(nameof(TestModeText));
        }

        public string TestModeText => Session.IsTestMode ? "■ Stop test" : "🧪 Mode test";

        private bool _isTogglingTestMode;
        public async void ToggleTestMode()
        {
            if (_isTogglingTestMode || IsInGame) return;
            _isTogglingTestMode = true;
            if (Session.IsTestMode)
            {
                await Session.StopTestModeAsync();
                StatusText = "En attente d'une game...";
            }
            else
            {
                await Session.StartTestModeAsync();
                if (Session.IsTestMode)
                    StatusText = $"Mode test · room {TestMode.Room}";
            }
            _isTogglingTestMode = false;
            OnPropertyChanged(nameof(TestModeText));
        }

        private bool _isInGame;
        public bool IsInGame
        {
            get => _isInGame;
            set { _isInGame = value; OnPropertyChanged(); }
        }

        private bool _isServerConnected;
        public bool IsServerConnected
        {
            get => _isServerConnected;
            set { _isServerConnected = value; OnPropertyChanged(); OnPropertyChanged(nameof(ServerStatusText)); }
        }
        public string ServerStatusText => _isServerConnected ? "Serveur connecté" : "Serveur déconnecté";

        private string _statusText = "En attente d'une game...";
        public string StatusText
        {
            get => _statusText;
            set { _statusText = value; OnPropertyChanged(); }
        }

        public string DiagnosticText => Session.DiagnosticText;
        public void RefreshDiagnostic() => OnPropertyChanged(nameof(DiagnosticText));

        public MainViewModel()
        {
            Session = new GameSessionViewModel(_signalR, Audio);

            Session.OnServerConnectionChanged += connected =>
                App.Current.Dispatcher.Invoke(() => IsServerConnected = connected);

            Audio.MasterVolumeChanged += _ =>
            {
                OnPropertyChanged(nameof(MasterVolume));
                OnPropertyChanged(nameof(MasterVolumePercent));
            };

            _poller.OnGameStarted  += () => App.Current.Dispatcher.Invoke(OnGameStarted);
            _poller.OnGameEnded    += () => App.Current.Dispatcher.Invoke(OnGameEnded);
            _poller.OnStateChanged += s  => App.Current.Dispatcher.Invoke(() => OnStateChanged(s));
            _poller.Start();
        }

        private void OnGameStarted()
        {
            IsInGame   = true;
            StatusText = "Game en cours";
        }

        private async void OnGameEnded()
        {
            IsInGame   = false;
            StatusText = "En attente d'une game...";
            await Session.OnGameEndedAsync();
            PlayerList.Clear();
        }

        // async void appelé à chaque tick : on saute le tick si le précédent n'est pas fini
        private bool _handlingState;

        private async void OnStateChanged(GameState state)
        {
            if (!state.IsInGame || _handlingState) return;
            _handlingState = true;
            try
            {
                if (Session.IsTestMode)
                {
                    // une vraie game démarre : on coupe le mode test avant de rejoindre sa room
                    await Session.StopTestModeAsync();
                    OnPropertyChanged(nameof(TestModeText));
                }
                await Session.OnStateAsync(state);
                if (Session.CurrentGameId != "")
                    StatusText = $"Game en cours · room {Session.CurrentGameId}";
                PlayerList.Update(state);
            }
            finally { _handlingState = false; }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public async ValueTask DisposeAsync()
        {
            _poller.Dispose();
            await Session.DisposeAsync();
        }
    }
}