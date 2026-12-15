using LoLProximityChat.Core.Audio;
using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.WPF.ViewModels
{
    public class GameSessionViewModel : IAsyncDisposable
    {
        private readonly SignalRClient _signalR;
        private readonly AppConfig _config = AppConfig.Load();
        private readonly DiscordRpcService _discord;
        private readonly MinimapTracker _tracker;

        private readonly AudioViewModel _audioVm;

        private Dictionary<string, string> _discordMapping = new();

        public event Action<bool>? OnServerConnectionChanged;

        private string _currentGameId = "";
        private string _localPlayerName = "";
        public string LocalPlayerName => _localPlayerName;
        public string CurrentGameId => _currentGameId;
        private bool _isConnected = false;

        // Diagnostic (ticket #7) : derniers états vus, lus par le panneau
        private bool _serverConnected;
        private (float x, float y)? _lastPos;
        private Dictionary<string, float> _lastVolumes = new();

        public GameSessionViewModel(SignalRClient signalR, AudioViewModel audioVm)
        {
            _signalR = signalR;
            _audioVm = audioVm;
            _discord = new DiscordRpcService(_config.DiscordClientId, _config.ServerUrl);

            _tracker = new MinimapTracker(
                _config.MinimapX,
                _config.MinimapY,
                _config.MinimapSize
            );

            _signalR.OnDiscordMapping += mapping =>
            {
                _discordMapping = mapping;
                App.Current.Dispatcher.Invoke(() => _audioVm.ApplyDiscordMapping(mapping));
            };

            _signalR.OnVolumesUpdated += async volumes =>
            {
                _lastVolumes = volumes;
                foreach (var (lolName, volume) in volumes)
                {
                    if (!_discordMapping.TryGetValue(lolName, out var discordUsername))
                        continue;

                    if (_discord.FindVoiceUserId(discordUsername) is not { } userId)
                        continue;

                    await _discord.SetUserVolumeAsync(userId, volume);
                }

                App.Current.Dispatcher.Invoke(() => _audioVm.UpdateVolumes(volumes));
            };

            _signalR.OnPlayerJoined += (playerName, _) =>
            {
                if (playerName != _localPlayerName)
                    App.Current.Dispatcher.Invoke(() => _audioVm.AddPlayer(playerName));
            };

            _signalR.OnExistingPlayers += players =>
            {
                App.Current.Dispatcher.Invoke(() =>
                {
                    foreach (var name in players)
                        if (name != _localPlayerName)
                            _audioVm.AddPlayer(name);
                });
            };

            _signalR.OnPlayerLeft += playerName =>
                App.Current.Dispatcher.Invoke(() => _audioVm.RemovePlayer(playerName));

            _signalR.OnConnectionChanged += connected =>
            {
                _serverConnected = connected;
                OnServerConnectionChanged?.Invoke(connected);
            };

            _signalR.OnReconnected += async () =>
            {
                if (_currentGameId != "" && _localPlayerName != "")
                {
                    await _signalR.JoinGameAsync(_currentGameId, _localPlayerName, _config.MyDiscordUsername);
                }
            };
        }

        private async Task EnsureConnectedAsync()
        {
            if (_isConnected) return;
            _isConnected = true;
            await _signalR.ConnectAsync();
            await _discord.ConnectAsync();
            await Task.Delay(500);
        }

        private CancellationTokenSource? _testCts;
        private Task _testRun = Task.CompletedTask;
        public bool IsTestMode => _testCts != null;

        public async Task StartTestModeAsync()
        {
            if (_testCts != null || _currentGameId != "") return;
            await EnsureConnectedAsync();
            if (_testCts != null || _currentGameId != "") return; // une vraie game a pu être rejointe pendant l'attente

            _localPlayerName = _config.MyDiscordUsername != "" ? _config.MyDiscordUsername : Environment.UserName;
            _currentGameId = TestMode.Room;
            _testCts = new CancellationTokenSource();
            _testRun = TestMode.RunAsync(_signalR, _localPlayerName, _config.MyDiscordUsername, _testCts.Token);
        }

        public async Task StopTestModeAsync()
        {
            var cts = _testCts;
            if (cts == null) return;
            _testCts = null;
            cts.Cancel();
            await _testRun;
            cts.Dispose();
            await OnGameEndedAsync(); // remet les volumes Discord à 100 % et quitte la room TEST
        }

        public async Task OnStateAsync(GameState state)
        {
            await EnsureConnectedAsync();

            var gameId = _currentGameId == "" ? GameRoom.TryGetGameId(state.Players, state.LocalPlayerName) : null;
            if (gameId != null)
            {
                _localPlayerName = state.LocalPlayerName;
                _currentGameId = gameId;
                Console.WriteLine($"[JOIN] room {gameId}");

                await _signalR.JoinGameAsync(_currentGameId, _localPlayerName, _config.MyDiscordUsername);

                // 🔥 Load ONNX model ici
                _tracker.LoadModel(
                    System.IO.Path.Combine(AppContext.BaseDirectory, "Core", "Models", "champion_classifier.onnx"),
                    System.IO.Path.Combine(AppContext.BaseDirectory, "Core", "Models", "champion_labels.json"),
                    state.LocalPlayer.ChampionName,
                    state.LocalPlayer.RawChampionName
                );
            }

            // 🔥 NOUVELLE LOGIQUE (REMPLACE TOUT)
            var pos = _tracker.Tick();
            _lastPos = pos;

            if (pos.HasValue && _currentGameId != "")
            {
                Console.WriteLine($"[TRACK] X={pos.Value.x:F0} Y={pos.Value.y:F0}");
                await _signalR.UpdatePositionAsync(
                    _currentGameId,
                    _localPlayerName,
                    pos.Value.x,
                    pos.Value.y
                );
            }
        }

        public string DiagnosticText
        {
            get
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"Serveur : {(_serverConnected ? "connecté" : "déconnecté")} · room {(_currentGameId == "" ? "—" : _currentGameId)}");
                if (!_serverConnected && _signalR.LastError is { } err)
                    sb.AppendLine($"  erreur : {err}");
                sb.AppendLine($"Tracker : {_tracker.State} · position {(_lastPos is { } p ? $"{p.x:F0}, {p.y:F0}" : "—")}");
                sb.AppendLine($"Discord : pipe {(_discord.IsPipeConnected ? "connecté" : "déconnecté")} · {_discord.Status}");
                sb.AppendLine($"Vocal : {(_discord.VoiceMembers.Count == 0 ? "aucun membre" : string.Join(", ", _discord.VoiceMembers.Keys))}");

                var players = _discordMapping.Keys.Union(_lastVolumes.Keys).Where(n => n != _localPlayerName);
                foreach (var name in players)
                {
                    var discordName = _discordMapping.GetValueOrDefault(name, "");
                    var voice = discordName == "" ? "pas de Discord"
                              : _discord.FindVoiceUserId(discordName) != null ? $"{discordName} trouvé dans le vocal"
                              : $"{discordName} absent du vocal";
                    var vol = _lastVolumes.TryGetValue(name, out var v) ? $"{v * 100:F0} %" : "—";
                    sb.AppendLine($"  {name} : volume {vol} · {voice}");
                }
                return sb.ToString().TrimEnd();
            }
        }

        public async Task ReconnectAsync()
        {
            await StopTestModeAsync(); // sinon la boucle test continue d'envoyer des positions dans TEST
            _isConnected = false;
            _currentGameId = "";
            _localPlayerName = "";
            _tracker.Reset();
            await _signalR.ConnectAsync();
        }

        public async Task OnGameEndedAsync()
        {
            foreach (var (_, userId) in _discord.VoiceMembers)
                await _discord.SetUserVolumeAsync(userId, 1f);

            if (_currentGameId != "")
                await _signalR.LeaveGameAsync(_currentGameId, _localPlayerName);

            _currentGameId = "";
            _localPlayerName = "";
            _tracker.Reset();
        }

        public async ValueTask DisposeAsync()
        {
            _tracker.Dispose();
            _discord.Dispose();
            await _signalR.DisposeAsync();
        }
    }
}