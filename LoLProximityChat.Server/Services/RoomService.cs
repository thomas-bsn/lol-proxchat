namespace LoLProximityChat.Server.Services
{
    public class RoomService
    {
        private class Player
        {
            public required string ConnectionId;
            public required string Discord;
            public (float x, float y)? Position; // null tant que le client n'en a pas envoyé
            public bool Dead; // a dead player is heard only by the dead
        }

        // gameId → playerName → joueur : un même pseudo dans deux rooms = deux joueurs distincts
        private readonly Dictionary<string, Dictionary<string, Player>> _rooms = new();
        private readonly Dictionary<string, (string gameId, string playerName)> _connections = new();
        private readonly object _lock = new();

        public void AddPlayer(string connectionId, string playerName, string gameId, string discordUsername)
        {
            lock (_lock)
            {
                RemovePlayerLocked(connectionId);
                if (!_rooms.TryGetValue(gameId, out var room))
                    _rooms[gameId] = room = new();
                // même pseudo dans la même room : reconnexion arrivée avant le OnDisconnected de l'ancienne connexion
                if (room.TryGetValue(playerName, out var previous))
                    _connections.Remove(previous.ConnectionId);
                room[playerName] = new Player { ConnectionId = connectionId, Discord = discordUsername };
                _connections[connectionId] = (gameId, playerName);
            }
        }

        // retourne le joueur retiré, ou null si cette connexion n'en possédait aucun
        public (string gameId, string playerName)? RemovePlayer(string connectionId)
        {
            lock (_lock) return RemovePlayerLocked(connectionId);
        }

        private (string gameId, string playerName)? RemovePlayerLocked(string connectionId)
        {
            if (!_connections.Remove(connectionId, out var key)) return null;
            var room = _rooms[key.gameId];
            room.Remove(key.playerName);
            if (room.Count == 0) _rooms.Remove(key.gameId);
            return key;
        }

        public List<string> GetPlayerNames(string gameId)
        {
            lock (_lock)
            {
                if (!_rooms.TryGetValue(gameId, out var room)) return new();
                return room.Keys.ToList();
            }
        }

        // retourne le mapping LoL → Discord pour tous les joueurs de la room
        public Dictionary<string, string> GetDiscordMapping(string gameId)
        {
            lock (_lock)
            {
                if (!_rooms.TryGetValue(gameId, out var room)) return new();
                return room.Where(p => p.Value.Discord != "").ToDictionary(p => p.Key, p => p.Value.Discord);
            }
        }

        // retourne la room du joueur de cette connexion, ou null s'il n'a pas rejoint
        public string? UpdatePosition(string connectionId, float x, float y)
        {
            lock (_lock)
            {
                if (!_connections.TryGetValue(connectionId, out var key)) return null;
                _rooms[key.gameId][key.playerName].Position = (x, y);
                return key.gameId;
            }
        }

        // retourne la room du joueur de cette connexion, ou null s'il n'a pas rejoint
        public string? SetDead(string connectionId, bool dead)
        {
            lock (_lock)
            {
                if (!_connections.TryGetValue(connectionId, out var key)) return null;
                _rooms[key.gameId][key.playerName].Dead = dead;
                return key.gameId;
            }
        }

        public Dictionary<string, (string connectionId, Dictionary<string, float> volumes)> ComputeVolumes(string gameId)
        {
            Dictionary<string, (string connectionId, (float x, float y) pos, bool dead)> positioned;
            List<string> unpositioned;
            HashSet<string> audible; // players with a Discord account: the only ones a listener can hear

            lock (_lock)
            {
                if (!_rooms.TryGetValue(gameId, out var room)) return new();
                // un joueur sans position reçue n'est pas auditeur, et les autres l'entendent à 0
                positioned   = room.Where(p => p.Value.Position.HasValue)
                                   .ToDictionary(p => p.Key, p => (p.Value.ConnectionId, p.Value.Position!.Value, p.Value.Dead));
                unpositioned = room.Where(p => !p.Value.Position.HasValue).Select(p => p.Key).ToList();
                audible      = room.Where(p => p.Value.Discord != "").Select(p => p.Key).ToHashSet();
            }

            var result = new Dictionary<string, (string, Dictionary<string, float>)>();

            foreach (var listener in positioned)
            {
                var volumes = new Dictionary<string, float>();
                foreach (var speaker in positioned)
                {
                    // a volume nobody can hear would only be a radar on that player's position
                    if (speaker.Key == listener.Key || !audible.Contains(speaker.Key)) continue;
                    // the dead hear everyone nearby, the living don't hear the dead
                    volumes[speaker.Key] = speaker.Value.dead && !listener.Value.dead
                        ? 0f : CalculateVolume(listener.Value.pos, speaker.Value.pos);
                }
                foreach (var speaker in unpositioned.Where(audible.Contains))
                    volumes[speaker] = 0f;

                result[listener.Key] = (listener.Value.connectionId, volumes);
            }

            return result;
        }

        private static float CalculateVolume(
            (float x, float y) listener,
            (float x, float y) speaker)
        {
            const float maxRange = 3500f;
            var distance = MathF.Sqrt(
                MathF.Pow(listener.x - speaker.x, 2) +
                MathF.Pow(listener.y - speaker.y, 2));
            if (distance >= maxRange) return 0f;
            var volume = 1f - (distance / maxRange);
            return MathF.Pow(volume, 2);
        }
    }
}