using System.Collections.Concurrent;

namespace LoLProximityChat.Server.Services
{
    // Who has Rift Voice open right now, by Discord username: the waiting screen shows it before any game
    public class PresenceService
    {
        public const int MaxQuery = 50; // a voice channel's worth of names, no more
        private readonly ConcurrentDictionary<string, string> _discordByConnection = new();

        public void Set(string connectionId, string discordUsername)
        {
            if (string.IsNullOrWhiteSpace(discordUsername)) _discordByConnection.TryRemove(connectionId, out _);
            else _discordByConnection[connectionId] = discordUsername.Trim();
        }

        public void Remove(string connectionId) => _discordByConnection.TryRemove(connectionId, out _);

        // Discord usernames are case-insensitive; answers only about the names asked
        public List<string> Online(IEnumerable<string> discordUsernames)
        {
            var online = new HashSet<string>(_discordByConnection.Values, StringComparer.OrdinalIgnoreCase);
            return discordUsernames.Take(MaxQuery).Where(n => n != null && online.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
