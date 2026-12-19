using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LoLProximityChat.App.Localization;
using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;
using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.App.ViewModels
{
    // Splash / Avatar are null until downloaded (or if unavailable): the card shows a team-tinted placeholder.
    // Avatar: the summoner icon, known for players seen in our custom lobby (and us, from the League client).
    // Test mode: one avatar per player in the TEST room, us first
    public record TestPlayerCard(string Name, Bitmap? Avatar, bool IsLocal, bool IsTalking);

    // Waiting screen: a player of our custom lobby
    public record LobbyPlayerCard(string Name, bool HasRiftVoice, Bitmap? Avatar);

    public record PlayerCard(string ChampionName, string SummonerName, bool IsDead, bool IsLocal, Bitmap? Splash, Bitmap? Avatar, bool IsTalking);

    public partial class MainViewModel : ObservableObject, IAsyncDisposable
    {
        private readonly LiveApiPoller _poller  = new();
        private readonly LobbyPoller _lobbyPoller = new();
        private readonly SignalRClient _signalR = new(AppConfig.Load().ServerUrl);
        private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };

        public GameSessionViewModel Session  { get; }
        public SettingsViewModel    Settings { get; } = new();
        public AudioViewModel       Voice    { get; } = new(); // mic, speakers and shortcuts, for the app's lifetime

        // ── Screen ────────────────────────────────────────────────────────────
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsFirstLaunch), nameof(IsWaiting), nameof(IsInGame), nameof(IsTestMode), nameof(IsProblem), nameof(ShowBackdrop), nameof(ShowVoiceBar))]
        private AppScreen _screen = AppScreen.Waiting;

        partial void OnScreenChanged(AppScreen value) => UpdateMicOpen();
        // The mic is only open in a room, in the settings, or on the first launch (its level bar)
        private void UpdateMicOpen() => Voice.Audio.SettingsOpen = IsSettingsOpen || IsFirstLaunch;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ProblemTitle), nameof(ProblemCause), nameof(ProblemFix))]
        private AppProblem _problem;

        public bool IsFirstLaunch => Screen == AppScreen.FirstLaunch;
        public bool IsWaiting     => Screen == AppScreen.Waiting;
        public bool IsInGame      => Screen == AppScreen.InGame;
        public bool IsTestMode    => Screen == AppScreen.TestMode;
        public bool ShowBackdrop  => IsWaiting || IsTestMode;
        public bool ShowVoiceBar  => IsInGame || IsTestMode; // the top bar's mic and deafen
        public bool IsProblem     => Screen == AppScreen.Problem;

        [ObservableProperty] private bool _isSettingsOpen;

        // Live API says we are in a game (the screen may still show a problem)
        private bool _lolInGame;

        // ── Waiting screen status dots and lobby ──────────────────────────────
        [ObservableProperty] private string _micStatusText    = "";
        [ObservableProperty] private string _serverStatusText = "";
        [ObservableProperty] private bool _micOk;
        [ObservableProperty] private bool _serverOk;
        [ObservableProperty] private IReadOnlyList<LobbyPlayerCard> _lobbyPlayers = [];
        [ObservableProperty] private string _lobbyHeader = "";
        public bool HasLobby => LobbyPlayers.Count > 0;
        partial void OnLobbyPlayersChanged(IReadOnlyList<LobbyPlayerCard> value) => OnPropertyChanged(nameof(HasLobby));

        private LobbyState? _lobby; // last custom lobby seen, null = none
        // Summoner icons by Riot ID: from the lobby, kept for the game that follows (the Live API has none). UI thread only.
        private readonly Dictionary<string, int> _iconIds = new(StringComparer.OrdinalIgnoreCase);
        private Bitmap? Icon(string riotId) => _iconIds.TryGetValue(riotId, out var id) ? Art(CardArt.SummonerIconUrls(id)) : null;

        // ── First launch: mic and mode (#41 mockup, screen 1) ─────────────────
        [ObservableProperty] private IReadOnlyList<MicChoice> _mics = [];
        [ObservableProperty] private MicChoice? _selectedMic;
        [ObservableProperty] private bool _isPushToTalk = true;
        partial void OnSelectedMicChanged(MicChoice? value) => Voice.Audio.Microphone = value?.Id; // first launch: the level bar follows the choice

        [RelayCommand] private void PickPushToTalk() => IsPushToTalk = true;
        [RelayCommand] private void PickVoiceActivity() => IsPushToTalk = false;

        // ── In game ───────────────────────────────────────────────────────────
        [ObservableProperty] private IReadOnlyList<PlayerCard> _allies  = [];
        [ObservableProperty] private IReadOnlyList<PlayerCard> _enemies = [];
        [ObservableProperty] private string _roomText = "";

        // ── Test mode ─────────────────────────────────────────────────────────
        public string LocalPlayerName => Session.LocalPlayerName;
        public bool CanTest => AppConfig.DevBuild; // the community build has no test mode
        [ObservableProperty] private IReadOnlyList<TestPlayerCard> _testPlayers = [];
        public bool TestRoomEmpty => TestPlayers.Count <= 1;
        partial void OnTestPlayersChanged(IReadOnlyList<TestPlayerCard> value) => OnPropertyChanged(nameof(TestRoomEmpty));

        private void UpdateTestPlayers()
        {
            var me = Session.LocalPlayerName;
            var players = Session.RoomPlayers.Prepend(me)
                .Select(name => new TestPlayerCard(name, Icon(name), name == me, Session.IsTalking(name)))
                .ToList();
            if (!players.SequenceEqual(TestPlayers)) TestPlayers = players;
        }

        // ── Problem ───────────────────────────────────────────────────────────
        public string ProblemTitle => Problem switch
        {
            AppProblem.ServerUnreachable => Loc.T("ServerUnreachableTitle"),
            AppProblem.UpdateRequired    => Loc.T("UpdateRequiredTitle"),
            _ => ""
        };

        public string ProblemCause => Problem switch
        {
            AppProblem.ServerUnreachable => Session.ServerError ?? Loc.T("ServerUnreachableCause"), // raw error: technical, not translated
            AppProblem.UpdateRequired    => Loc.T("UpdateRequiredCause"),
            _ => ""
        };

        public string ProblemFix => Problem switch
        {
            AppProblem.ServerUnreachable => Loc.T("ServerUnreachableFix"),
            AppProblem.UpdateRequired    => Loc.T("UpdateRequiredFix"),
            _ => ""
        };

        [ObservableProperty] private bool _isBusy;

        // ── Diagnostics ───────────────────────────────────────────────────────
        [ObservableProperty] private string _diagnosticText = "";

        public MainViewModel()
        {
            Session = new GameSessionViewModel(_signalR, Voice.Audio);
            Session.RoomPlayers.CollectionChanged += (_, _) => { if (IsTestMode) UpdateTestPlayers(); };
            Session.TalkingChanged += () =>
            {
                if (IsTestMode) UpdateTestPlayers();
                if (_lastState != null) UpdateCards(_lastState); // the ring follows the voice, not the Live API's polls
            };

            _poller.OnGameStarted  += () => Dispatcher.UIThread.Post(() => { _lolInGame = true; Refresh(); });
            _poller.OnGameEnded    += () => Dispatcher.UIThread.Post(() => OnGameEndedAsync().LogErrors("Game end"));
            _poller.OnStateChanged += s  => Dispatcher.UIThread.Post(() => OnStateChangedAsync(s).LogErrors("Game state"));
            _poller.Start();

            _lobbyPoller.OnLobbyChanged += l => Dispatcher.UIThread.Post(() => OnLobbyChangedAsync(l).LogErrors("Lobby"));
            _lobbyPoller.Start();

            Loc.Changed += () =>
            {
                OnPropertyChanged(string.Empty); // getters (problem texts, proximity) read the new language
                Refresh();
            };

            _refreshTimer.Tick += (_, _) =>
            {
                Session.UpdatePresenceAsync(_lobbyPoller.LocalSummoner?.RiotId, _lobby?.Members ?? []).LogErrors("Presence");
                Refresh();
            };
            _refreshTimer.Start();
            _ = Session.StartAsync();
            Refresh();
        }

        // Called every second and on every game/link event: recomputes the screen and the status lines.
        private void Refresh()
        {
            var config = AppConfig.Load();
            var (screen, problem) = ScreenRules.Pick(new AppStatus(
                VoiceChosen:       config.VoiceMode != null,
                ConnectionChecked: Session.ConnectionChecked,
                ServerConnected:   Session.ServerConnected,
                InGame:            _lolInGame,
                TestMode:          Session.IsTestMode,
                UpdateRequired:    Session.UpdateRequired));
            Screen  = screen;
            Problem = problem;
            if (IsFirstLaunch && Mics.Count == 0)
            {
                Mics = MicDevices.List(Loc.T("DefaultMic"));
                SelectedMic = Mics[0];
            }
            if (_lobbyPoller.LocalSummoner is { IconId: { } myIcon } local) _iconIds[local.RiotId] = myIcon;
            if (IsTestMode) UpdateTestPlayers();
            if (IsFirstLaunch || IsWaiting || IsTestMode) // these screens show the splash art wall
            {
                var art = FirstLaunchChampions.Select(c => Art(CardArt.SplashUrls(c, 0))).ToArray();
                if (!art.SequenceEqual(FirstLaunchArt)) FirstLaunchArt = art;
            }
            OnPropertyChanged(nameof(ProblemCause)); // the server error text can change without the problem changing
            OnPropertyChanged(nameof(LocalPlayerName));

            ServerOk = Session.ServerConnected;
            ServerStatusText = Loc.T(Session.ServerConnected ? "Connected"
                             : Session.ConnectionChecked ? "Unreachable" : "Connecting");
            if (IsWaiting)
            {
                var mic = MicDevices.NameOf(config.MicDeviceId);
                MicOk = mic != null;
                MicStatusText = mic ?? Loc.T("MicNotFound");
            }
            var players = _lobby is { } lobby
                ? ScreenRules.LobbyRoster(lobby.Members, Session.OnlineRiotIds, lobby.LocalName)
                    .Select(p => new LobbyPlayerCard(p.RiotId, p.HasRiftVoice, Icon(p.RiotId))).ToList()
                : [];
            if (!players.SequenceEqual(LobbyPlayers)) LobbyPlayers = players;
            LobbyHeader = $"{Loc.T("InYourLobby")} · {players.Count}";

            RoomText = Session.CurrentGameId != "" ? Loc.T("Room", Session.CurrentGameId)
                     : Session.NotCustomGame ? Loc.T("NotCustomGame") : "";
            DiagnosticText = Session.DiagnosticText + "\n" + Loc.T("DiagLobby", _lobbyPoller.Status);
        }

        // ── Commands ──────────────────────────────────────────────────────────
        // "Let's go": saves the mic and the mode; the next refresh leaves the first launch screen
        [RelayCommand]
        private void Start()
        {
            var config = AppConfig.Load();
            config.MicDeviceId = SelectedMic?.Id;
            config.VoiceMode = IsPushToTalk ? TalkMode.PushToTalk : TalkMode.VoiceActivity;
            config.Save();
            Voice.Audio.Microphone = config.MicDeviceId;
            Voice.IsVoiceActivity = !IsPushToTalk;
            Refresh();
        }

        [RelayCommand]
        private void ToggleSettings()
        {
            IsSettingsOpen = !IsSettingsOpen;
            UpdateMicOpen();
            if (IsSettingsOpen) Voice.RefreshDevices();
            else Voice.CancelCapture();
        }

        [RelayCommand]
        private async Task TryWithoutLeague()
        {
            if (IsBusy || _lolInGame || !CanTest) return;
            IsBusy = true;
            try { await Session.StartTestModeAsync(_lobbyPoller.LocalSummoner?.RiotId); }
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
            _lastState = null;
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
                await Session.OnStateAsync(state, _lobbyPoller.IsCustomGame);
                UpdateCards(state);
                Refresh();
            }
            finally { _handlingState = false; }
        }

        private async Task OnLobbyChangedAsync(LobbyState? lobby)
        {
            _lobby = lobby;
            if (lobby != null) foreach (var (riotId, icon) in lobby.IconIds) _iconIds[riotId] = icon;
            if (_lolInGame || _handlingState) return;
            _handlingState = true;
            try
            {
                await Session.OnLobbyAsync(lobby);
                Refresh();
            }
            finally { _handlingState = false; }
        }

        private GameState? _lastState; // the cards' last game state, redrawn when someone starts or stops talking

        private void UpdateCards(GameState state)
        {
            _lastState = state;
            var myTeam = state.LocalPlayer?.Team ?? "ORDER";
            var meDead = state.LocalPlayer?.IsDead ?? false;
            List<PlayerCard> Cards(bool mine) => state.Players
                .Where(p => (p.Team == myTeam) == mine)
                // Talking on allies only: on an enemy it would reveal a player hidden in the fog of war
                .Select(p => new PlayerCard(p.ChampionName, p.Name, p.IsDead, p.IsLocalPlayer,
                    Splash(p),
                    Icon(p.Name),
                    // the living don't hear the dead: only a dead player sees them talk
                    mine && (!p.IsDead || meDead) && Session.IsTalking(p.Name)))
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
        private readonly Dictionary<string, int> _artTries = new();
        private readonly Dictionary<string, Bitmap?> _artBitmaps = new();

        // null until the download ends: cards are rebuilt on every Live API tick, which picks it up.
        private Bitmap? Art(IReadOnlyList<string> urls)
        {
            if (urls.Count == 0) return null;
            if (!_artFetches.TryGetValue(urls[0], out var fetch))
                _artFetches[urls[0]] = fetch = CardArt.FetchAsync(urls, ArtCacheDir, ArtHttp);
            // offline or Data Dragon slow: 5 more tries, 5 s apart, then the tinted placeholder stays
            if (fetch.IsCompleted && !(fetch.IsCompletedSuccessfully && fetch.Result != null)
                && _artTries.GetValueOrDefault(urls[0]) < 5)
            {
                _artTries[urls[0]] = _artTries.GetValueOrDefault(urls[0]) + 1;
                _artFetches[urls[0]] = FetchLaterAsync(urls);
            }
            if (!fetch.IsCompletedSuccessfully || fetch.Result is not { } path) return null;
            if (!_artBitmaps.TryGetValue(path, out var bitmap))
            {
                try { bitmap = new Bitmap(path); }
                catch (Exception ex) { Console.WriteLine($"[CardArt] {path}: {ex.Message}"); }
                _artBitmaps[path] = bitmap;
            }
            return bitmap;
        }

        // Skin whose art a card shows: a chroma's parent skin. Until Data Dragon answers, the played skin (or base).
        private readonly Dictionary<(string, int), Task<int>> _artSkins = new();
        private int ArtSkin(PlayerInfo p)
        {
            if (p.SkinId == 0) return 0;
            if (!_artSkins.TryGetValue((p.RawChampionName, p.SkinId), out var skin))
                _artSkins[(p.RawChampionName, p.SkinId)] = skin = CardArt.ArtSkinNumAsync(p.RawChampionName, p.SkinId, ArtHttp);
            return skin.IsCompletedSuccessfully ? skin.Result : p.SkinId;
        }

        private Bitmap? Splash(PlayerInfo p)
        {
            var art = Art(CardArt.SplashUrls(p.RawChampionName, ArtSkin(p), p.ChampionName));
            return art != null && p.IsDead ? Grey(art) : art;
        }

        // Black and white copy of an art, for dead players' cards
        private readonly Dictionary<Bitmap, Bitmap> _greyArt = new();
        private Bitmap Grey(Bitmap art)
        {
            if (_greyArt.TryGetValue(art, out var grey)) return grey;
            var size = art.PixelSize;
            var stride = size.Width * 4;
            var pixels = new byte[stride * size.Height];
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                var ptr = handle.AddrOfPinnedObject();
                art.CopyPixels(new Avalonia.PixelRect(size), ptr, pixels.Length, stride); // Bgra8888, premultiplied
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    var l = (byte)((pixels[i] * 29 + pixels[i + 1] * 150 + pixels[i + 2] * 77) >> 8);
                    pixels[i] = pixels[i + 1] = pixels[i + 2] = l;
                }
                grey = new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul,
                                  ptr, size, art.Dpi, stride);
            }
            finally { handle.Free(); }
            return _greyArt[art] = grey;
        }

        private static async Task<string?> FetchLaterAsync(IReadOnlyList<string> urls)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            return await CardArt.FetchAsync(urls, ArtCacheDir, ArtHttp);
        }

        // First launch background (design #11): loading art of a few champions, tinted tiles until downloaded
        private static readonly string[] FirstLaunchChampions = ["Ahri", "Jinx", "Yasuo", "Lux", "Thresh", "Ekko", "Garen", "Vi", "Leona", "Ezreal"];
        [ObservableProperty] private Bitmap?[] _firstLaunchArt = new Bitmap?[10];

        public async ValueTask DisposeAsync()
        {
            _refreshTimer.Stop();
            _poller.Dispose();
            _lobbyPoller.Dispose();
            await Session.DisposeAsync();
            Voice.Dispose();
        }
    }
}
