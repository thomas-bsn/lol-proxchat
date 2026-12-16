using System.Collections.Frozen;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.SignalR;

namespace LoLProximityChat.Server.Hubs
{
    // L'identité (room + pseudo) est fixée par JoinGame et dérivée ensuite de Context.ConnectionId :
    // un client ne peut ni déplacer ni sortir un autre joueur.
    public class ProximityHub : Hub
    {
        private readonly RoomService _rooms;
        private readonly ServerStats _stats;
        private readonly PresenceService _presence;
        private readonly ILogger<ProximityHub> _logger;
        private readonly TurnCredentials _turn;

        // turn: optional, without it (tests, no TURN_SECRET) the voice gets STUN only
        public ProximityHub(RoomService rooms, ServerStats stats, PresenceService presence, ILogger<ProximityHub> logger, TurnCredentials? turn = null)
        {
            _turn = turn ?? new TurnCredentials(null, null);
            _rooms  = rooms;
            _stats  = stats;
            _presence = presence;
            _logger = logger;
        }

        // Older clients (no ?v= or a lower one) get "UpdateRequired" and are dropped
        public const int MinClientVersion = 4; // 2: clients report their death (SetDead); 3: and their champion (SetChampion); 4: own voice over WebRTC (SendSignal)

        public override async Task OnConnectedAsync()
        {
            var version = int.TryParse(Context.GetHttpContext()?.Request.Query["v"], out var v) ? v : 0;
            if (version < MinClientVersion)
            {
                await Clients.Caller.SendAsync("UpdateRequired");
                Context.Abort();
                return;
            }
            _stats.Connected(Context.ConnectionId);
            await base.OnConnectedAsync();
        }

        public async Task JoinGame(string gameId, string playerName, string discordUsername)
        {
            if (string.IsNullOrWhiteSpace(gameId) || string.IsNullOrWhiteSpace(playerName))
                throw new HubException("gameId et playerName sont requis");

            await LeaveGame(); // rejoindre une autre room quitte la précédente

            // a reconnecting player is still listed under its old connection: not one of the others
            var existing = _rooms.GetPlayerNames(gameId).Where(name => name != playerName).ToList();

            _presence.Set(Context.ConnectionId, discordUsername ?? "");
            await Groups.AddToGroupAsync(Context.ConnectionId, gameId);
            _rooms.AddPlayer(Context.ConnectionId, playerName, gameId, discordUsername ?? "");

            // Notifie les autres
            await Clients.OthersInGroup(gameId).SendAsync("PlayerJoined", playerName, discordUsername);

            // Envoie au nouveau les joueurs présents, puis à tout le monde le mapping Discord à jour
            await Clients.Caller.SendAsync("ExistingPlayers", existing);
            await Clients.Group(gameId).SendAsync("DiscordMapping", _rooms.GetDiscordMapping(gameId));

            _logger.LogInformation("[JOIN] {Player} → room {GameId} | déjà présents : {Existing}",
                playerName, gameId, string.Join(", ", existing));
        }

        public async Task UpdatePosition(float x, float y)
        {
            var gameId = _rooms.UpdatePosition(Context.ConnectionId, x, y);
            if (gameId is null) return; // pas encore rejoint
            _stats.Positions.Add();
            await SendVolumesAsync(gameId);
        }

        public async Task SetDead(bool dead)
        {
            if (_rooms.SetDead(Context.ConnectionId, dead) is { } gameId)
                await SendVolumesAsync(gameId);
        }

        // The app says who it is on Discord as soon as it connects, before any game
        public void SetDiscord(string discordUsername) => _presence.Set(Context.ConnectionId, discordUsername ?? "");

        // Which of these Discord usernames (the asker's voice channel) have Rift Voice open
        public List<string> WhoHasRiftVoice(List<string> discordUsernames) => _presence.Online(discordUsernames ?? new());

        // champion: Data Dragon key ("Zed"), team: "ORDER" or "CHAOS"; shown on /admin only
        public Task SetChampion(string champion, int skin, string team)
        {
            champion = champion ?? "";
            if (champion.Length > 40 || !champion.All(char.IsAsciiLetterOrDigit)) champion = "";
            _rooms.SetChampion(Context.ConnectionId, champion, Math.Max(0, skin), team is "ORDER" or "CHAOS" ? team : "");
            return Task.CompletedTask;
        }

        // WebRTC signaling (#43): kinds a client may relay, and the payload cap (SDP and candidates are untrusted input)
        private static readonly FrozenSet<string> SignalKinds = new[] { "offer", "answer", "candidate" }.ToFrozenSet();
        public const int MaxSignalPayload = 16 * 1024;

        // Relays an offer, answer or ICE candidate to a player of the caller's room. false: refused, nothing sent
        public async Task<bool> SendSignal(string toPlayer, string kind, string payload)
        {
            if (toPlayer is null || kind is null || payload is null) return false;
            if (!SignalKinds.Contains(kind) || payload.Length > MaxSignalPayload) return false;
            if (_rooms.FindPeer(Context.ConnectionId, toPlayer) is not (string from, string toConnectionId)) return false;
            await Clients.Client(toConnectionId).SendAsync("SignalReceived", from, kind, payload);
            return true;
        }

        // ICE servers with fresh TURN credentials (#44); null when the caller has not joined a room, so the relay serves players only
        public List<TurnCredentials.IceServer>? GetIceServers() => _rooms.InRoom(Context.ConnectionId) ? _turn.IceServers() : null;

        private async Task SendVolumesAsync(string gameId)
        {
            var volumeMap = _rooms.ComputeVolumes(gameId);
            foreach (var (_, (connId, volumes)) in volumeMap)
                await Clients.Client(connId).SendAsync("VolumesUpdated", volumes);
            _stats.VolumeMessages.Add(volumeMap.Count);
        }

        public async Task LeaveGame()
        {
            if (_rooms.RemovePlayer(Context.ConnectionId) is not (string gameId, string playerName)) return;
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, gameId);
            await Clients.Group(gameId).SendAsync("PlayerLeft", playerName);
            _logger.LogInformation("[LEAVE] {Player} ← room {GameId}", playerName, gameId);
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            _stats.Disconnected(Context.ConnectionId);
            _presence.Remove(Context.ConnectionId);
            if (_rooms.RemovePlayer(Context.ConnectionId, "lost") is (string gameId, string playerName))
            {
                await Clients.Group(gameId).SendAsync("PlayerLeft", playerName);
                _logger.LogInformation("[DISCONNECT] {Player} ← room {GameId}", playerName, gameId);
            }
            await base.OnDisconnectedAsync(exception);
        }
    }
}