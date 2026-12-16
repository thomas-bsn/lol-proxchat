using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LoLProximityChat.App.Localization;
using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.App.ViewModels
{
    // Splash / Avatar are null until downloaded (or if unavailable): the card shows a team-tinted placeholder.
    // Test mode: one avatar per player in the TEST room, us first
    public record TestPlayerCard(string Name, Bitmap? Avatar, bool IsLocal, bool IsTalking);

    public record VoiceMemberCard(string Name, bool HasRiftVoice, Bitmap? Avatar);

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
        [NotifyPropertyChangedFor(nameof(IsFirstLaunch), nameof(IsWaiting), nameof(IsInGame), nameof(IsTestMode), nameof(IsProblem), nameof(ShowBackdrop))]
        private AppScreen _screen = AppScreen.Waiting;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ProblemTitle), nameof(ProblemCause), nameof(ProblemFix))]
        private AppProblem _problem;

        public bool IsFirstLaunch => Screen == AppScreen.FirstLaunch;
        public bool IsWaiting     => Screen == AppScreen.Waiting;
        public bool IsInGame      => Screen == AppScreen.InGame;
        public bool IsTestMode    => Screen == AppScreen.TestMode;
        public bool ShowBackdrop  => IsWaiting || IsTestMode;
        public bool IsProblem     => Screen == AppScreen.Problem;

        [ObservableProperty] private bool _isSettingsOpen;

        // Settings > Discord row
        [ObservableProperty] private bool _isDiscordLinked;
        [ObservableProperty] private string _discordAccountText = "";

        // Live API says we are in a game (the screen may still show a problem)
        private bool _lolInGame;

        // ── Waiting screen status lines ───────────────────────────────────────
        [ObservableProperty] private string _discordStatusText = "";
        [ObservableProperty] private string _voiceStatusText   = "—";
        [ObservableProperty] private string _serverStatusText  = "";
        [ObservableProperty] private bool _discordOk;
        [ObservableProperty] private bool _voiceOk;
        [ObservableProperty] private bool _serverOk;
        [ObservableProperty] private IReadOnlyList<VoiceMemberCard> _voiceMembers = [];
        [ObservableProperty] private string _voiceHeader = "";

        // Link Discord popup: a loading state until Discord authenticates, then the failure and its cause if any
        [ObservableProperty] private bool _isLinking;
        [ObservableProperty] private bool _isLinkFailed;
        [ObservableProperty] private string _linkFailCause = "";
        [ObservableProperty] private string _linkFailDetail = "";

        // ── In game ───────────────────────────────────────────────────────────
        [ObservableProperty] private IReadOnlyList<PlayerCard> _allies  = [];
        [ObservableProperty] private IReadOnlyList<PlayerCard> _enemies = [];
        [ObservableProperty] private string _roomText = "";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ProximityText))]
        private bool _proximityEnabled = true;
        public string ProximityText => Loc.T(ProximityEnabled ? "ProximityOn" : "ProximityOff");

        partial void OnProximityEnabledChanged(bool value) => Session.ProximityEnabled = value;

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
                .Select(name => new TestPlayerCard(name,
                    (name == me ? Session.DiscordUser : Session.FindVoiceUser(name)) is { } user ? Art([CardArt.AvatarUrl(user)]) : null,
                    name == me, Session.IsTalking(name)))
                .ToList();
            if (!players.SequenceEqual(TestPlayers)) TestPlayers = players;
        }

        // ── Problem ───────────────────────────────────────────────────────────
        public string ProblemTitle => Problem switch
        {
            AppProblem.DiscordClosed     => Loc.T("DiscordClosedTitle"),
            AppProblem.ServerUnreachable => Loc.T("ServerUnreachableTitle"),
            AppProblem.NotInVoiceChannel => Loc.T("NotInVoiceTitle"),
            AppProblem.UpdateRequired    => Loc.T("UpdateRequiredTitle"),
            _ => ""
        };

        public string ProblemCause => Problem switch
        {
            AppProblem.DiscordClosed     => Loc.T("DiscordClosedCause"),
            AppProblem.ServerUnreachable => Session.ServerError ?? Loc.T("ServerUnreachableCause"), // raw error: technical, not translated
            AppProblem.NotInVoiceChannel => Loc.T("NotInVoiceCause"),
            AppProblem.UpdateRequired    => Loc.T("UpdateRequiredCause"),
            _ => ""
        };

        public string ProblemFix => Problem switch
        {
            AppProblem.DiscordClosed     => Loc.T("DiscordClosedFix"),
            AppProblem.ServerUnreachable => Loc.T("ServerUnreachableFix"),
            AppProblem.NotInVoiceChannel => Loc.T("NotInVoiceFix"),
            AppProblem.UpdateRequired    => Loc.T("UpdateRequiredFix"),
            _ => ""
        };

        [ObservableProperty] private bool _isBusy;

        // ── Diagnostics ───────────────────────────────────────────────────────
        [ObservableProperty] private string _diagnosticText = "";

        public MainViewModel()
        {
            Session = new GameSessionViewModel(_signalR);
            Session.DiscordLinkChanged += Refresh;
            Session.TalkingChanged += () =>
            {
                if (_lolInGame && _lastState is { } s) UpdateCards(s);
                else if (IsTestMode) UpdateTestPlayers();
            };
            Session.RoomPlayers.CollectionChanged += (_, _) => { if (IsTestMode) UpdateTestPlayers(); };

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
                TestMode:          Session.IsTestMode,
                UpdateRequired:    Session.UpdateRequired));
            Screen  = screen;
            Problem = problem;
            if (IsTestMode) UpdateTestPlayers();
            if (IsFirstLaunch || IsWaiting || IsTestMode) // these screens show the splash art wall
            {
                var art = FirstLaunchChampions.Select(c => Art(CardArt.SplashUrls(c, 0))).ToArray();
                if (!art.SequenceEqual(FirstLaunchArt)) FirstLaunchArt = art;
            }
            OnPropertyChanged(nameof(ProblemCause)); // the server error text can change without the problem changing
            OnPropertyChanged(nameof(LocalPlayerName));

            IsDiscordLinked = Session.DiscordLinked;
            DiscordAccountText = Session.DiscordUser?.Username ?? Loc.T(Session.DiscordLinked ? "Linked" : "NotLinked");
            DiscordOk = Session.DiscordRunning;
            DiscordStatusText = Session.DiscordStatus;
            ServerOk = Session.ServerConnected;
            ServerStatusText = Loc.T(Session.ServerConnected ? "Connected"
                             : Session.ConnectionChecked ? "Unreachable" : "Connecting");
            VoiceOk = Session.InVoiceChannel == true;
            VoiceStatusText = Session.InVoiceChannel switch
            {
                true  => Loc.T("VoiceCount", Session.VoiceMemberNames.Count),
                false => Loc.T("NotInVoiceChannel"),
                null  => "—"
            };
            var members = ScreenRules.VoiceRoster(
                    Session.VoiceMemberNames, Session.RoomDiscordNames, Session.MyDiscordUsername)
                .Select(m => new VoiceMemberCard(m.Name, m.HasRiftVoice,
                    Session.FindVoiceMember(m.Name) is { } user ? Art([CardArt.AvatarUrl(user)]) : null))
                .ToList();
            if (!members.SequenceEqual(VoiceMembers)) VoiceMembers = members;
            VoiceHeader = $"{Loc.T("InYourVoiceChannel")} · {members.Count}";

            if (IsLinking) UpdateLinkProgress();

            RoomText = Session.CurrentGameId == "" ? "" : Loc.T("Room", Session.CurrentGameId);
            DiagnosticText = Session.DiagnosticText + "\n" + Loc.T("DiagLobby", _lobbyPoller.Status);
        }

        // ── Commands ──────────────────────────────────────────────────────────
        // Opens Discord's authorization popup; the screen moves on once Discord accepts
        [RelayCommand]
        private async Task LinkDiscord()
        {
            IsLinkFailed = false;
            IsLinking = true;
            await Session.LinkDiscordAsync();
            Refresh();
        }

        // Still waiting on Discord or the server: keep loading. Otherwise close the popup, or show why it failed.
        private void UpdateLinkProgress()
        {
            var key = Session.DiscordStatusKey;
            if (key is "DiscordWaitingAuth" or "DiscordNotConnected") return;
            IsLinking = false;
            if (key == "DiscordAuthorized") return;
            LinkFailCause  = Loc.T(key + "Cause", AppConfig.Load().ServerUrl);
            LinkFailDetail = Session.DiscordStatus;
            IsLinkFailed = true;
        }

        [RelayCommand]
        private void CloseLink() => IsLinking = IsLinkFailed = false;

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
            if (IsBusy || _lolInGame || !CanTest) return;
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
            var meDead = state.LocalPlayer?.IsDead ?? false;
            List<PlayerCard> Cards(bool mine) => state.Players
                .Where(p => (p.Team == myTeam) == mine)
                // Talking on allies only: on an enemy it would reveal a player hidden in the fog of war
                .Select(p => new PlayerCard(p.ChampionName, p.Name, p.IsDead, p.IsLocalPlayer,
                    Splash(p),
                    Session.FindVoiceUser(p.Name) is { } user ? Art([CardArt.AvatarUrl(user)]) : null,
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
        private readonly Dictionary<string, Bitmap?> _artBitmaps = new();

        // null until the download ends: cards are rebuilt on every Live API tick, which picks it up.
        private Bitmap? Art(IReadOnlyList<string> urls)
        {
            if (urls.Count == 0) return null;
            if (!_artFetches.TryGetValue(urls[0], out var fetch))
                _artFetches[urls[0]] = fetch = CardArt.FetchAsync(urls, ArtCacheDir, ArtHttp);
            if (fetch.IsCompleted && !(fetch.IsCompletedSuccessfully && fetch.Result != null))
                _artFetches[urls[0]] = FetchLaterAsync(urls); // offline or Data Dragon down: try again in 30 s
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
            var art = Art(CardArt.SplashUrls(p.RawChampionName, ArtSkin(p)));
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
            await Task.Delay(TimeSpan.FromSeconds(30));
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
        }
    }
}
