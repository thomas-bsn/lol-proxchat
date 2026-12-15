using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.App.ViewModels
{
    // Splash / Avatar are null until downloaded (or if unavailable): the card shows a team-tinted placeholder.
    public record PlayerCard(string ChampionName, string SummonerName, bool IsDead, bool IsLocal, Bitmap? Splash, Bitmap? Avatar, bool IsTalking);

    public partial class MainViewModel : ObservableObject, IAsyncDisposable
    {
        private readonly LiveApiPoller _poller  = new();
        private readonly LobbyPoller _lobbyPoller = new();
        private readonly SignalRClient _signalR = new(AppConfig.Load().ServerUrl);
        private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };

        public GameSessionViewModel Session  { get; }
        public SettingsViewModel    Settings { get; } = new();

        // ── Screen ────────────────────────────────────────────────────────────
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsFirstLaunch), nameof(IsWaiting), nameof(IsInGame), nameof(IsTestMode), nameof(IsProblem))]
        private AppScreen _screen = AppScreen.Waiting;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ProblemTitle), nameof(ProblemCause), nameof(ProblemFix))]
        private AppProblem _problem;

        public bool IsFirstLaunch => Screen == AppScreen.FirstLaunch;
        public bool IsWaiting     => Screen == AppScreen.Waiting;
        public bool IsInGame      => Screen == AppScreen.InGame;
        public bool IsTestMode    => Screen == AppScreen.TestMode;
        public bool IsProblem     => Screen == AppScreen.Problem;

        [ObservableProperty] private bool _isSettingsOpen;

        // Settings > Discord row
        [ObservableProperty] private bool _isDiscordLinked;
        [ObservableProperty] private string _discordAccountText = "";

        // Live API says we are in a game (the screen may still show a problem)
        private bool _lolInGame;

        // ── Waiting screen status lines ───────────────────────────────────────
        [ObservableProperty] private string _discordStatusText = "Connecting…";
        [ObservableProperty] private string _voiceStatusText   = "—";
        [ObservableProperty] private string _serverStatusText  = "Connecting…";
        [ObservableProperty] private bool _discordOk;
        [ObservableProperty] private bool _voiceOk;
        [ObservableProperty] private bool _serverOk;
        [ObservableProperty] private IReadOnlyList<VoiceMember> _voiceMembers = [];

        // ── In game ───────────────────────────────────────────────────────────
        [ObservableProperty] private IReadOnlyList<PlayerCard> _allies  = [];
        [ObservableProperty] private IReadOnlyList<PlayerCard> _enemies = [];
        [ObservableProperty] private string _roomText = "";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ProximityText))]
        private bool _proximityEnabled = true;
        public string ProximityText => ProximityEnabled ? "Proximity on" : "Proximity off";

        partial void OnProximityEnabledChanged(bool value) => Session.ProximityEnabled = value;

        // ── Test mode ─────────────────────────────────────────────────────────
        public string LocalPlayerName => Session.LocalPlayerName;
        public ObservableCollection<string> TestFriends => Session.RoomPlayers;

        // ── Problem ───────────────────────────────────────────────────────────
        public string ProblemTitle => Problem switch
        {
            AppProblem.DiscordClosed     => "Discord is closed",
            AppProblem.ServerUnreachable => "Can't reach the Rift Voice server",
            AppProblem.NotInVoiceChannel => "You're not in a voice channel",
            _ => ""
        };

        public string ProblemCause => Problem switch
        {
            AppProblem.DiscordClosed     => "Rift Voice changes your friends' volumes through the Discord app, and it isn't running on this PC.",
            AppProblem.ServerUnreachable => Session.ServerError ?? "The server didn't answer.",
            AppProblem.NotInVoiceChannel => "Proximity only works on the people in your Discord voice channel.",
            _ => ""
        };

        public string ProblemFix => Problem switch
        {
            AppProblem.DiscordClosed     => "Open Discord, then try again.",
            AppProblem.ServerUnreachable => "Check your internet connection and the server address in Settings, then try again.",
            AppProblem.NotInVoiceChannel => "Join the voice channel of your friends in Discord.",
            _ => ""
        };

        [ObservableProperty] private bool _isBusy;

        // ── Diagnostics ───────────────────────────────────────────────────────
        [ObservableProperty] private string _diagnosticText = "";

        public MainViewModel()
        {
            Session = new GameSessionViewModel(_signalR);
            Session.DiscordLinkChanged += Refresh;
            Session.TalkingChanged += () => { if (_lolInGame && _lastState is { } s) UpdateCards(s); };

            _poller.OnGameStarted  += () => Dispatcher.UIThread.Post(() => { _lolInGame = true; Refresh(); });
            _poller.OnGameEnded    += () => Dispatcher.UIThread.Post(() => OnGameEndedAsync().LogErrors("Game end"));
            _poller.OnStateChanged += s  => Dispatcher.UIThread.Post(() => OnStateChangedAsync(s).LogErrors("Game state"));
            _poller.Start();

            _lobbyPoller.OnLobbyChanged += l => Dispatcher.UIThread.Post(() => OnLobbyChangedAsync(l).LogErrors("Lobby"));
            _lobbyPoller.Start();

            _refreshTimer.Tick += (_, _) => Refresh();
            _refreshTimer.Start();
            _ = Session.StartAsync();
            Refresh();
        }

        // Called every second and on every game/link event: recomputes the screen and the status lines.
        private void Refresh()
        {
            var (screen, problem) = ScreenRules.Pick(new AppStatus(
                DiscordLinked:     Session.DiscordLinked,
                ConnectionChecked: Session.ConnectionChecked,
                DiscordRunning:    Session.DiscordRunning,
                ServerConnected:   Session.ServerConnected,
                InVoiceChannel:    Session.InVoiceChannel,
                InGame:            _lolInGame,
                TestMode:          Session.IsTestMode));
            Screen  = screen;
            Problem = problem;
            OnPropertyChanged(nameof(ProblemCause)); // the server error text can change without the problem changing
            OnPropertyChanged(nameof(LocalPlayerName));

            IsDiscordLinked = Session.DiscordLinked;
            DiscordAccountText = Session.DiscordUser?.Username ?? (Session.DiscordLinked ? "Linked" : "Not linked");
            DiscordOk = Session.DiscordRunning;
            DiscordStatusText = Session.DiscordStatus;
            ServerOk = Session.ServerConnected;
            ServerStatusText = Session.ServerConnected ? "Connected"
                             : Session.ConnectionChecked ? "Unreachable" : "Connecting…";
            VoiceOk = Session.InVoiceChannel == true;
            VoiceStatusText = Session.InVoiceChannel switch
            {
                true  => $"{Session.VoiceMemberNames.Count} in your channel",
                false => "Not in a voice channel",
                null  => "—"
            };
            var members = ScreenRules.VoiceRoster(
                Session.VoiceMemberNames, Session.RoomDiscordNames, Session.MyDiscordUsername);
            if (!members.SequenceEqual(VoiceMembers)) VoiceMembers = members;

            RoomText = Session.CurrentGameId == "" ? "" : $"Room {Session.CurrentGameId}";
            DiagnosticText = Session.DiagnosticText;
        }

        // ── Commands ──────────────────────────────────────────────────────────
        // Opens Discord's authorization popup; the screen moves on once Discord accepts
        [RelayCommand]
        private Task LinkDiscord() => Session.LinkDiscordAsync();

        [RelayCommand]
        private async Task UnlinkDiscord()
        {
            await Session.UnlinkDiscordAsync();
            IsSettingsOpen = false;
            Refresh();
        }

        [RelayCommand]
        private void ToggleSettings() => IsSettingsOpen = !IsSettingsOpen;

        [RelayCommand]
        private async Task TryWithoutLeague()
        {
            if (IsBusy || _lolInGame) return;
            IsBusy = true;
            try { await Session.StartTestModeAsync(); }
            finally { IsBusy = false; Refresh(); }
        }

        [RelayCommand]
        private async Task StopTest()
        {
            if (IsBusy) return;
            IsBusy = true;
            try { await Session.StopTestModeAsync(); }
            finally { IsBusy = false; Refresh(); }
        }

        [RelayCommand]
        private async Task TryAgain()
        {
            if (IsBusy) return;
            IsBusy = true;
            try { await Session.ReconnectAsync(); }
            finally { IsBusy = false; Refresh(); }
        }

        // ── Game events ───────────────────────────────────────────────────────
        private async Task OnGameEndedAsync()
        {
            _lolInGame = false;
            Allies  = [];
            Enemies = [];
            await Session.OnGameEndedAsync();
            Refresh();
        }

        // Called on every poll: skip it if the previous one isn't done
        private bool _handlingState;

        private async Task OnStateChangedAsync(GameState state)
        {
            if (!state.IsInGame || _handlingState) return;
            _handlingState = true;
            try
            {
                if (Session.IsTestMode)
                {
                    // a real game starts: stop test mode before joining its room
                    await Session.StopTestModeAsync();
                }
                await Session.OnStateAsync(state);
                UpdateCards(state);
                Refresh();
            }
            finally { _handlingState = false; }
        }

        private async Task OnLobbyChangedAsync(LobbyState? lobby)
        {
            if (_lolInGame || _handlingState) return;
            _handlingState = true;
            try
            {
                await Session.OnLobbyAsync(lobby);
                Refresh();
            }
            finally { _handlingState = false; }
        }

        private GameState? _lastState;

        private void UpdateCards(GameState state)
        {
            _lastState = state;
            var myTeam = state.LocalPlayer?.Team ?? "ORDER";
            List<PlayerCard> Cards(bool mine) => state.Players
                .Where(p => (p.Team == myTeam) == mine)
                // Talking on allies only: on an enemy it would reveal a player hidden in the fog of war
                .Select(p => new PlayerCard(p.ChampionName, p.Name, p.IsDead, p.IsLocalPlayer,
                    Art(CardArt.SplashUrls(p.RawChampionName, p.SkinId)),
                    Session.FindVoiceUser(p.Name) is { } user ? Art([CardArt.AvatarUrl(user)]) : null,
                    mine && Session.IsTalking(p.Name)))
                .ToList();

            var allies  = Cards(true);
            var enemies = Cards(false);
            if (!allies.SequenceEqual(Allies))   Allies  = allies;
            if (!enemies.SequenceEqual(Enemies)) Enemies = enemies;
        }

        private static readonly HttpClient ArtHttp = new() { Timeout = TimeSpan.FromSeconds(10) };
        private static readonly string ArtCacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiftVoice", "art");
        private readonly Dictionary<string, Task<string?>> _artFetches = new();
        private readonly Dictionary<string, Bitmap?> _artBitmaps = new();

        // null until the download ends: cards are rebuilt on every Live API tick, which picks it up.
        // shortcut: a failed download is not retried until the app restarts, retry on game start if it bites.
        private Bitmap? Art(IReadOnlyList<string> urls)
        {
            if (urls.Count == 0) return null;
            if (!_artFetches.TryGetValue(urls[0], out var fetch))
                _artFetches[urls[0]] = fetch = CardArt.FetchAsync(urls, ArtCacheDir, ArtHttp);
            if (!fetch.IsCompletedSuccessfully || fetch.Result is not { } path) return null;
            if (!_artBitmaps.TryGetValue(path, out var bitmap))
            {
                try { bitmap = new Bitmap(path); }
                catch (Exception ex) { Console.WriteLine($"[CardArt] {path}: {ex.Message}"); }
                _artBitmaps[path] = bitmap;
            }
            return bitmap;
        }

        public async ValueTask DisposeAsync()
        {
            _refreshTimer.Stop();
            _poller.Dispose();
            _lobbyPoller.Dispose();
            await Session.DisposeAsync();
        }
    }
}
