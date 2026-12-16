using Microsoft.AspNetCore.SignalR.Client;

namespace LoLProximityChat.Core.Services
{
    public class SignalRClient : IAsyncDisposable
    {
        private HubConnection? _connection;
        private readonly string _serverUrl;
        public string? LastError { get; private set; } // dernière erreur de connexion, affichée par le diagnostic

        // Bump when client and server stop understanding each other; the server turns away older clients
        public const int ProtocolVersion = 4;
        public bool UpdateRequired { get; private set; }

        public event Action<string, string>?                 OnPlayerJoined;
        public event Action<string>?                         OnPlayerLeft;
        public event Action<Dictionary<string, float>>?      OnVolumesUpdated;
        public event Action<bool>?                           OnConnectionChanged;
        public event Action?                                 OnReconnected;
        public event Action<List<string>>?                   OnExistingPlayers;
        public event Action<Dictionary<string, string>>?     OnDiscordMapping;
        public event Action<string, string, string>?         OnSignalReceived; // from (Riot ID), kind, payload

        public SignalRClient(string serverUrl)
        {
            _serverUrl = serverUrl;
        }

        public async Task ConnectAsync()
        {
            if (_connection is not null)
                await _connection.DisposeAsync();

            _connection = new HubConnectionBuilder()
                .WithUrl($"{_serverUrl}/proximity?v={ProtocolVersion}")
                .WithAutomaticReconnect(new[] { 0, 2000, 5000, 10000, 30000 }
                    .Select(ms => TimeSpan.FromMilliseconds(ms)).ToArray())
                .Build();

            _connection.On<string, string>("PlayerJoined",
                (name, discord) => OnPlayerJoined?.Invoke(name, discord));
            _connection.On<string>("PlayerLeft",
                name => OnPlayerLeft?.Invoke(name));
            _connection.On<Dictionary<string, float>>("VolumesUpdated",
                volumes => OnVolumesUpdated?.Invoke(volumes));
            _connection.On<List<string>>("ExistingPlayers",
                names => OnExistingPlayers?.Invoke(names));
            _connection.On<Dictionary<string, string>>("DiscordMapping",
                mapping => OnDiscordMapping?.Invoke(mapping));
            _connection.On<string, string, string>("SignalReceived",
                (from, kind, payload) => OnSignalReceived?.Invoke(from, kind, payload));
            var connection = _connection;
            _connection.On("UpdateRequired", () =>
            {
                UpdateRequired = true;
                _ = Task.Run(() => connection.StopAsync()); // not awaited here: StopAsync waits for this handler
            });

            _connection.Reconnected  += async _ =>
            {
                OnConnectionChanged?.Invoke(true);
                OnReconnected?.Invoke();
                await Task.CompletedTask;
            };
            _connection.Reconnecting += _ => { OnConnectionChanged?.Invoke(false); return Task.CompletedTask; };
            _connection.Closed       += _ => { OnConnectionChanged?.Invoke(false); return Task.CompletedTask; };

            for (int i = 0; i < 5; i++)
            {
                try
                {
                    await _connection.StartAsync();
                    LastError = null;
                    OnConnectionChanged?.Invoke(true);
                    OnReconnected?.Invoke();
                    return;
                }
                catch (Exception ex)
                {
                    LastError = $"{_serverUrl} : {ex.GetBaseException().Message}";
                    Console.WriteLine($"[SignalR] Tentative {i + 1}/5 échouée : {ex.Message}");
                    OnConnectionChanged?.Invoke(false);
                    if (i < 4)
                        await Task.Delay(2000 * (i + 1));
                }
            }

            Console.WriteLine("[SignalR] Impossible de se connecter après 5 tentatives.");
        }

        public async Task JoinGameAsync(string gameId, string playerName, string discordUsername)
        {
            if (_connection is null || _connection.State != HubConnectionState.Connected) return;
            await _connection.InvokeAsync("JoinGame", gameId, playerName, discordUsername);
        }

        // le serveur déduit room et pseudo de la connexion (fixés par JoinGameAsync)
        public async Task UpdatePositionAsync(float x, float y)
        {
            if (_connection is null || _connection.State != HubConnectionState.Connected) return;
            await _connection.InvokeAsync("UpdatePosition", x, y);
        }

        public async Task SetDeadAsync(bool dead)
        {
            if (_connection is null || _connection.State != HubConnectionState.Connected) return;
            await _connection.InvokeAsync("SetDead", dead);
        }

        // champion: Data Dragon key ("Zed"), team: "ORDER" | "CHAOS"; the server only shows them on /admin
        // false: not connected, nothing sent
        public async Task<bool> SetChampionAsync(string champion, int skin, string team)
        {
            if (_connection is null || _connection.State != HubConnectionState.Connected) return false;
            await _connection.InvokeAsync("SetChampion", champion, skin, team);
            return true;
        }

        // Lets the others' waiting screen show that this Discord user has Rift Voice open
        public async Task<bool> SetDiscordAsync(string discordUsername)
        {
            if (_connection is null || _connection.State != HubConnectionState.Connected) return false;
            await _connection.InvokeAsync("SetDiscord", discordUsername);
            return true;
        }

        // Which of these Discord usernames have Rift Voice open; null when it cannot be known (offline, older server)
        public async Task<List<string>?> WhoHasRiftVoiceAsync(IEnumerable<string> discordUsernames)
        {
            if (_connection is null || _connection.State != HubConnectionState.Connected) return null;
            try { return await _connection.InvokeAsync<List<string>>("WhoHasRiftVoice", discordUsernames.ToList()); }
            catch (Microsoft.AspNetCore.SignalR.HubException) { return null; } // a server from before this method
        }

        // WebRTC signaling to a player of this room; kind: "offer" | "answer" | "candidate".
        // false: not connected when called, refused (other room, unknown kind, payload over 16 KB), or a server from before #43
        public async Task<bool> SendSignalAsync(string toPlayer, string kind, string payload)
        {
            if (_connection is null || _connection.State != HubConnectionState.Connected) return false;
            try { return await _connection.InvokeAsync<bool>("SendSignal", toPlayer, kind, payload); }
            catch (Microsoft.AspNetCore.SignalR.HubException) { return false; }
        }

        // STUN + TURN servers for the voice peers (#44), the TURN credentials valid one day.
        // null: not connected, not in a room, or a server from before #44
        public async Task<List<IceServer>?> GetIceServersAsync()
        {
            if (_connection is null || _connection.State != HubConnectionState.Connected) return null;
            try { return await _connection.InvokeAsync<List<IceServer>?>("GetIceServers"); }
            catch (Microsoft.AspNetCore.SignalR.HubException) { return null; }
        }

        public async Task LeaveGameAsync()
        {
            if (_connection is null || _connection.State != HubConnectionState.Connected) return;
            await _connection.InvokeAsync("LeaveGame");
        }

        public async ValueTask DisposeAsync()
        {
            if (_connection is not null)
                await _connection.DisposeAsync();
        }
    }

    // An ICE server as RTCIceServer takes it: Username and Credential only for TURN
    public record IceServer(List<string> Urls, string? Username, string? Credential);
}