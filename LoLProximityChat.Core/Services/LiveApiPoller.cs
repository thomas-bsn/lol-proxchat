using System.Text.Json;
using LoLProximityChat.Core.Models;

namespace LoLProximityChat.Core.Services
{
    public class LiveApiPoller : IDisposable
    {
        private const string BaseUrl      = "https://127.0.0.1:2999";
        // A lag or loading screen makes single requests time out: only this many failures in a row (~5 s) end the game.
        public const int FailuresBeforeGameEnd = 20;

        private static readonly HttpClient _http = new(new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
        })
        {
            Timeout     = TimeSpan.FromSeconds(2),
            BaseAddress = new Uri(BaseUrl)
        };

        private readonly Func<Task<GameState>> _fetch;
        private readonly int _pollIntervalMs;
        private readonly Func<bool> _gameRunning;
        private CancellationTokenSource? _cts;
        private bool _wasInGame;
        private int _failures;

        public event Action<GameState>? OnStateChanged;
        public event Action?            OnGameStarted;
        public event Action?            OnGameEnded;

        public LiveApiPoller(Func<Task<GameState>>? fetch = null, int pollIntervalMs = 250, // deaths and respawns show within a quarter second
                             Func<bool>? gameRunning = null)
        {
            _fetch = fetch ?? FetchStateAsync;
            // game closed (end or Alt+F4): no need to wait for the failures, each one takes ~2 s on Windows
            _gameRunning = gameRunning ?? (() => System.Diagnostics.Process.GetProcessesByName("League of Legends").Length > 0);
            _pollIntervalMs = pollIntervalMs;
        }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            _ = PollLoopAsync(_cts.Token);
        }

        public void Stop() => _cts?.Cancel();

        private async Task PollLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var state = await _fetch();
                    _failures = 0;
                    HandleTransition(state);
                    OnStateChanged?.Invoke(state);
                }
                catch
                {
                    if (_wasInGame && (++_failures >= FailuresBeforeGameEnd || !_gameRunning()))
                    {
                        _wasInGame = false;
                        OnGameEnded?.Invoke();
                        OnStateChanged?.Invoke(new GameState { IsInGame = false });
                    }
                }

                await Task.Delay(_pollIntervalMs, ct).ConfigureAwait(false);
            }
        }

        private void HandleTransition(GameState state)
        {
            if (state.IsInGame && !_wasInGame)
            {
                _wasInGame = true;
                OnGameStarted?.Invoke();
            }
            else if (!state.IsInGame && _wasInGame)
            {
                _wasInGame = false;
                OnGameEnded?.Invoke();
            }
        }

        private static async Task<GameState> FetchStateAsync()
        {
            var activeJson = await _http.GetStringAsync("/liveclientdata/activeplayer");
            var active     = JsonSerializer.Deserialize<ActivePlayer>(activeJson);
            var localName  = active?.Name ?? "";

            var listJson = await _http.GetStringAsync("/liveclientdata/playerlist");
            var players  = JsonSerializer.Deserialize<List<PlayerInfo>>(listJson) ?? [];

            foreach (var p in players)
                p.IsLocalPlayer = p.Name == localName;

            // récupère le temps de jeu
            var statsJson = await _http.GetStringAsync("/liveclientdata/gamestats");
            var stats     = JsonSerializer.Deserialize<GameStats>(statsJson);

            return new GameState
            {
                IsInGame        = true,
                LocalPlayerName = localName,
                Players         = players,
                GameTime        = stats?.GameTime ?? 0f
            };
        }

        public void Dispose() => Stop();
    }
}