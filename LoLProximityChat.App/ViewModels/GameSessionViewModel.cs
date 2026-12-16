using System.Collections.ObjectModel;
using Avalonia.Threading;
using LoLProximityChat.App.Localization;
using LoLProximityChat.Core.Audio;
using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;
using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.App.ViewModels
{
    // Glue between the LoL Live API, the minimap tracker, the server, the room's voice and Discord.
    public class GameSessionViewModel : IAsyncDisposable
    {
        private readonly SignalRClient _signalR;
        private readonly AppConfig _config = AppConfig.Load();
        private readonly DiscordRpcService _discord;
        private readonly MinimapTracker _tracker;
        private readonly TrackerLoop _trackerLoop;
        private readonly VoiceSession _voice; // the room's voice: peers, volumes from the server (#45)
        private WindowsAudio? _audio; // mic + speakers, open while in a room

        private Dictionary<string, string> _discordMapping = new();

        // "" until Discord has authenticated the linked account
        public string MyDiscordUsername => _discord.CurrentUser?.Username ?? "";

        public bool DiscordLinked => _discord.AccessToken != null;
        public DiscordUser? DiscordUser => _discord.CurrentUser;
        public event Action? DiscordLinkChanged;

        private string _currentGameId = "";
        private bool _joinedAtLoading;  // room joined on the loading screen, before League's live API answers
        private (string Id, string LocalName)? _lobbyRoom; // the custom lobby's room, joined once the game starts
        private bool _modelLoaded;
        private string _localPlayerName = "";
        public string LocalPlayerName => _localPlayerName;
        public string CurrentGameId => _currentGameId;
        private bool _isConnected = false;

        // Other players in the room (test mode shows them as cards). UI thread only.
        public ObservableCollection<string> RoomPlayers { get; } = [];

        // Read by the screen rules and the status lines
        public bool ConnectionChecked { get; private set; }
        public bool ServerConnected { get; private set; }
        public string? ServerError => _signalR.LastError;
        public bool UpdateRequired => _signalR.UpdateRequired;
        public bool DiscordRunning => _discord.IsPipeConnected;
        public string DiscordStatus => Loc.T(_discord.Status, _discord.StatusDetail);
        public string DiscordStatusKey => _discord.Status;
        public DiscordUser? FindVoiceMember(string discordName) => _discord.FindVoiceUser(discordName);
        public bool? InVoiceChannel { get; private set; }
        public IReadOnlyCollection<string> VoiceMemberNames => _discord.VoiceMembers.Keys;
        // Discord usernames of the players in our room: they have Rift Voice
        // Discord users known to have Rift Voice: our room's players, and those online by the server
        public IEnumerable<string> RoomDiscordNames => _discordMapping.Values.Concat(_onlineDiscordNames);
        private IReadOnlyList<string> _onlineDiscordNames = [];
        private string? _sentPresence; // the server forgets it on reconnect: null = send again
        private DateTime _lastPresencePoll;
        private bool _pollingPresence;

        // Called every second by the main window: says who we are, and asks which voice members have Rift Voice (every 3 s)
        public async Task UpdatePresenceAsync()
        {
            if (_pollingPresence || !ServerConnected || DateTime.UtcNow - _lastPresencePoll < TimeSpan.FromSeconds(3)) return;
            _pollingPresence = true;
            _lastPresencePoll = DateTime.UtcNow;
            try
            {
                if (MyDiscordUsername != _sentPresence && await _signalR.SetDiscordAsync(MyDiscordUsername))
                    _sentPresence = MyDiscordUsername;
                var members = VoiceMemberNames.ToList();
                _onlineDiscordNames = members.Count == 0 ? [] : await _signalR.WhoHasRiftVoiceAsync(members) ?? [];
            }
            finally { _pollingPresence = false; }
        }

        // The Discord account of a LoL player, if they are in our voice channel
        public DiscordUser? FindVoiceUser(string lolName)
        {
            var discordName = lolName == _localPlayerName ? MyDiscordUsername
                : _discordMapping.GetValueOrDefault(lolName, "");
            return discordName == "" ? null : _discord.FindVoiceUser(discordName);
        }

        // Discord says this LoL player is talking (callers show it for allies only). Event on the UI thread.
        public bool IsTalking(string lolName) => FindVoiceUser(lolName) is { } user && _discord.IsSpeaking(user.Id);
        public event Action? TalkingChanged;

        // Diagnostic: last seen states
        private (float x, float y)? _lastPos;

        public GameSessionViewModel(SignalRClient signalR)
        {
            _signalR = signalR;
            _discord = new DiscordRpcService(_config.DiscordClientId, _config.ServerUrl,
                _config.DiscordAccessToken == "" ? null : _config.DiscordAccessToken);
            _discord.OnLinkChanged += () =>
            {
                var config = AppConfig.Load();
                config.DiscordAccessToken = _discord.AccessToken ?? "";
                config.Save();
                RejoinAsync().LogErrors("Rejoin"); // a room joined before Discord authenticated sent an empty Discord name: nobody could find us
                Dispatcher.UIThread.Post(() => DiscordLinkChanged?.Invoke());
            };

            _tracker = new MinimapTracker(
                _config.MinimapX,
                _config.MinimapY,
                _config.MinimapSize
            );
            _trackerLoop = new TrackerLoop(_tracker.Tick, SendPositionAsync);

            _discord.OnVoiceMembersChanged += members => InVoiceChannel = members.Count > 0;
            _discord.OnSpeakingChanged += (_, _) => Dispatcher.UIThread.Post(() => TalkingChanged?.Invoke());

            _signalR.OnDiscordMapping += mapping => _discordMapping = mapping;

            _voice = new VoiceSession(_signalR); // applies VolumesUpdated to each incoming voice

            _signalR.OnPlayerJoined += (playerName, _) => Dispatcher.UIThread.Post(() => AddRoomPlayer(playerName));

            _signalR.OnExistingPlayers += players => Dispatcher.UIThread.Post(() =>
            {
                foreach (var name in players)
                    AddRoomPlayer(name);
            });

            _signalR.OnPlayerLeft += playerName =>
            {
                // the server only resends the mapping on join; copy so readers never see a dictionary being changed
                _discordMapping = _discordMapping.Where(kv => kv.Key != playerName).ToDictionary(kv => kv.Key, kv => kv.Value);
                Dispatcher.UIThread.Post(() => RoomPlayers.Remove(playerName));
            };

            _signalR.OnConnectionChanged += connected => ServerConnected = connected;

            _signalR.OnReconnected += () => RejoinAsync().LogErrors("Rejoin");
        }

        private bool? _sentDead; // the server forgets it on (re)join: null = send again
        private string? _sentChampion; // same

        private async Task RejoinAsync()
        {
            _sentDead = null;
            _sentChampion = null;
            _sentPresence = null;
            if (_currentGameId != "" && _localPlayerName != "")
            {
                await StartVoiceAsync(_localPlayerName); // fresh calls to everyone the server lists again
                await _signalR.JoinGameAsync(_currentGameId, _localPlayerName, MyDiscordUsername);
            }
        }

        // Before every JoinGame: the server answers it with ExistingPlayers, which start the calls. Mic always open (#47 adds push-to-talk).
        private async Task StartVoiceAsync(string localName)
        {
            await _voice.JoinAsync(localName);
            if (_audio != null) return;
            // off the UI thread: WASAPI objects made on an STA thread can't be used by NAudio's audio threads
            var audio = await Task.Run(() => new WindowsAudio(_voice));
            if (Interlocked.CompareExchange(ref _audio, audio, null) != null) audio.Dispose(); // a rejoin raced us
        }

        private void StopVoice()
        {
            _voice.Leave();
            Interlocked.Exchange(ref _audio, null)?.Dispose();
        }

        // Tracker loop thread
        private async Task SendPositionAsync(float x, float y)
        {
            _lastPos = (x, y);
            if (_currentGameId != "")
                await _signalR.UpdatePositionAsync(x, y);
        }

        private void AddRoomPlayer(string name)
        {
            if (name != _localPlayerName && !RoomPlayers.Contains(name))
                RoomPlayers.Add(name);
        }

        public Task StartAsync() => EnsureConnectedAsync();

        private async Task EnsureConnectedAsync()
        {
            if (_isConnected) return;
            _isConnected = true;
            await _signalR.ConnectAsync();
            await _discord.ConnectAsync();
            await Task.Delay(500);
            ConnectionChecked = true;
        }

        public Task LinkDiscordAsync() => _discord.LinkAsync();

        public async Task UnlinkDiscordAsync()
        {
            await ResetDiscordVolumesAsync(); // no volume left lowered once we lose control
            _discord.Unlink();
        }

        private CancellationTokenSource? _testCts;
        private Task _testRun = Task.CompletedTask;
        public bool IsTestMode => _testCts != null;

        public async Task StartTestModeAsync()
        {
            if (_testCts != null || (_currentGameId != "" && !_joinedAtLoading)) return;
            await EnsureConnectedAsync();
            if (_testCts != null || (_currentGameId != "" && !_joinedAtLoading)) return; // a real game may have been joined meanwhile

            _joinedAtLoading = false;
            _localPlayerName = MyDiscordUsername != "" ? MyDiscordUsername : Environment.UserName;
            _currentGameId = TestMode.Room;
            _testCts = new CancellationTokenSource();
            await StartVoiceAsync(_localPlayerName);
            _testRun = TestMode.RunAsync(_signalR, _localPlayerName, MyDiscordUsername, _testCts.Token);
        }

        public async Task StopTestModeAsync()
        {
            var cts = _testCts;
            if (cts == null) return;
            _testCts = null;
            cts.Cancel();
            await _testRun;
            cts.Dispose();
            await OnGameEndedAsync(); // hang up, Discord volumes back to normal and leave the TEST room
        }

        public async Task OnStateAsync(GameState state)
        {
            await EnsureConnectedAsync();

            // Usually joined on the loading screen already: then nothing to join
            var gameId = GameRoom.TryGetGameId(state.Players, state.LocalPlayerName);
            if (gameId != null && gameId != _currentGameId)
                await JoinRoomAsync(gameId, state.LocalPlayerName);
            if (gameId != null) _joinedAtLoading = false;

            if (_currentGameId != "" && state.LocalPlayer is { } me && me.IsDead != _sentDead)
            {
                _sentDead = me.IsDead;
                await _signalR.SetDeadAsync(me.IsDead);
            }

            // joined on the loading screen, before the live API knew the champion: send it now
            if (_currentGameId != "" && state.LocalPlayer is { } local)
            {
                var champion = local.RawChampionName[(local.RawChampionName.LastIndexOf('_') + 1)..]; // Data Dragon key
                var sent = $"{champion}/{local.SkinId}/{local.Team}";
                // marked sent only once it went out: while reconnecting, the next poll tries again
                if (sent != _sentChampion && await _signalR.SetChampionAsync(champion, local.SkinId, local.Team))
                    _sentChampion = sent;
            }

            if (gameId != null && !_modelLoaded)
            {
                _modelLoaded = true;

                // League's window and settings are only known once the game runs
                var (x, y, size) = AppConfig.Load().MinimapRegion();
                _tracker.SetRegion(x, y, size);

                // off the UI thread: the first load takes a while (the loop is stopped, nothing else uses the tracker)
                await Task.Run(() => _tracker.LoadModel(
                    System.IO.Path.Combine(AppContext.BaseDirectory, "Core", "Models", "champion_classifier.onnx"),
                    System.IO.Path.Combine(AppContext.BaseDirectory, "Core", "Models", "champion_labels.json"),
                    state.LocalPlayer?.ChampionName ?? "",
                    state.LocalPlayer?.RawChampionName ?? ""
                ));
                _trackerLoop.Start();
            }
        }

        // Called every LCU poll until League's live API answers. null = no custom lobby.
        // Rift Voice is active in game only: the lobby's room is joined when the game process starts
        // (loading screen) and left when it closes; the live API then gives the same room.
        public async Task OnLobbyAsync(LobbyState? lobby)
        {
            if (IsTestMode || (_currentGameId != "" && !_joinedAtLoading)) return;

            var gameRunning = LeagueGameRunning();
            if (lobby != null && GameRoom.FromLobby(lobby.Members) is { } id)
                _lobbyRoom = (id, lobby.LocalName);
            else if (!gameRunning)
                _lobbyRoom = null; // the lobby itself is gone while the game runs: keep its room until then

            if (!gameRunning)
            {
                if (_joinedAtLoading) await OnGameEndedAsync(); // closed before the live API answered
                return;
            }
            if (_lobbyRoom is { } room && room.Id != _currentGameId)
            {
                await EnsureConnectedAsync();
                await JoinRoomAsync(room.Id, room.LocalName);
                _joinedAtLoading = true;
            }
        }

        private static bool LeagueGameRunning()
        {
            var processes = System.Diagnostics.Process.GetProcessesByName("League of Legends");
            foreach (var p in processes) p.Dispose();
            return processes.Length > 0;
        }

        private async Task JoinRoomAsync(string gameId, string localName)
        {
            _localPlayerName = localName;
            _currentGameId = gameId;
            _sentDead = null;
            _sentChampion = null;
            Console.WriteLine($"[JOIN] room {gameId}");
            Dispatcher.UIThread.Post(RoomPlayers.Clear); // the server sends ExistingPlayers for the new room
            await StartVoiceAsync(localName);
            await _signalR.JoinGameAsync(_currentGameId, _localPlayerName, MyDiscordUsername);
        }

        public string DiagnosticText
        {
            get
            {
                var sb = new System.Text.StringBuilder();
                string Connected(bool on) => Loc.T(on ? "ConnectedLower" : "Disconnected");
                sb.AppendLine(Loc.T("DiagServer", Connected(ServerConnected), _currentGameId == "" ? "—" : _currentGameId));
                if (!ServerConnected && _signalR.LastError is { } err)
                    sb.AppendLine(Loc.T("DiagError", err));
                sb.AppendLine(Loc.T("DiagTracker", Loc.T(_tracker.State == TrackingState.Locked ? "TrackerLocked" : "TrackerScanning"),
                    _lastPos is { } p ? $"{p.x:F0}, {p.y:F0}" : "—"));
                sb.AppendLine("  " + _tracker.Debug);
                var heard = _voice.ConnectedPeers.ToList();
                sb.AppendLine(Loc.T("DiagRiftVoice", heard.Count == 0 ? "—" : string.Join(", ", heard)));
                sb.AppendLine(Loc.T("DiagDiscord", Connected(_discord.IsPipeConnected), DiscordStatus));
                sb.AppendLine(Loc.T("DiagVoice", _discord.VoiceMembers.Count == 0 ? Loc.T("DiagNoMembers") : string.Join(", ", _discord.VoiceMembers.Keys)));

                var players = _discordMapping.Keys.Where(n => n != _localPlayerName); // no per-player volume: it would show enemy distance
                foreach (var name in players)
                {
                    var discordName = _discordMapping.GetValueOrDefault(name, "");
                    var voice = discordName == "" ? Loc.T("DiagNoDiscord")
                              : _discord.FindVoiceUserId(discordName) != null ? Loc.T("DiagFoundInVoice", discordName)
                              : Loc.T("DiagNotInVoice", discordName);
                    sb.AppendLine($"  {name}: {voice}");
                }
                return sb.ToString().TrimEnd();
            }
        }

        // "Try again": reconnects the server and Discord, then rejoins the game on the next tick
        public async Task ReconnectAsync()
        {
            await StopTestModeAsync(); // otherwise the test loop keeps sending positions to TEST
            StopVoice();
            _isConnected = false;
            _currentGameId = "";
            _joinedAtLoading = false;
            _modelLoaded = false;
            _localPlayerName = "";
            await _trackerLoop.StopAsync();
            _tracker.Reset();
            await EnsureConnectedAsync();
        }

        // Settings > Restore volumes: original volume (default) or 100 %
        public Task ResetDiscordVolumesAsync() => _discord.ResetVolumesAsync(AppConfig.Load().RestoreVolumes);

        public async Task OnGameEndedAsync()
        {
            await _trackerLoop.StopAsync(); // no position sent after leaving, and no tick racing the reset
            await ResetDiscordVolumesAsync();
            StopVoice();

            if (_currentGameId != "")
                await _signalR.LeaveGameAsync();

            _currentGameId = "";
            _localPlayerName = "";
            _joinedAtLoading = false;
            _modelLoaded = false;
            _discordMapping = new();
            _tracker.Reset();
            Dispatcher.UIThread.Post(RoomPlayers.Clear);
        }

        public async ValueTask DisposeAsync()
        {
            await _trackerLoop.StopAsync();
            StopVoice();
            _tracker.Dispose();
            _discord.Dispose();
            await _signalR.DisposeAsync();
        }
    }
}
