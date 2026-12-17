using System.Collections.Concurrent;

namespace LoLProximityChat.Server.Services
{
    // Who has Rift Voice open right now, by Riot ID: the waiting screen shows it before any game
    public class PresenceService
    {
        public const int MaxQuery = 50; // a lobby's worth of names and more, no more
        private readonly ConcurrentDictionary<string, string> _riotIdByConnection = new();

        public void Set(string connectionId, string riotId)
        {
            if (string.IsNullOrWhiteSpace(riotId)) _riotIdByConnection.TryRemove(connectionId, out _);
            else _riotIdByConnection[connectionId] = riotId.Trim();
        }

        public void Remove(string connectionId) => _riotIdByConnection.TryRemove(connectionId, out _);

        // Riot IDs are case-insensitive; answers only about the names asked
        public List<string> Online(IEnumerable<string> riotIds)
        {
            var online = new HashSet<string>(_riotIdByConnection.Values, StringComparer.OrdinalIgnoreCase);
            return riotIds.Take(MaxQuery).Where(n => n != null && online.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
