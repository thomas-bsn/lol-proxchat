using LoLProximityChat.Core.Models;

namespace LoLProximityChat.Core.Services
{
    // Room id = hash of the human players' Riot IDs. The lobby (LCU) and the game (Live Client API)
    // must give the same id, so nobody changes room when the game loads.
    public static class GameRoom
    {
        // null = not ready to join yet. Solo (Practice Tool) is allowed.
        public static string? TryGetGameId(List<PlayerInfo> players, string localPlayerName)
            => localPlayerName == "" ? null : FromLobby(players.Where(p => !p.IsBot).Select(p => p.Name));

        public static string? FromLobby(IEnumerable<string> riotIds)
        {
            // Riot IDs are case-insensitive; the two APIs are not guaranteed to agree on case
            var names = riotIds.Select(n => n.Trim().ToLowerInvariant()).OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (names.Count == 0)
                return null;

            var bytes = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(string.Join("_", names)));
            return Convert.ToHexString(bytes)[..8];
        }

        // #64: the Live API alone never puts us in a new room outside a custom game (Riot policy); isCustomGame comes
        // from the League client's gameflow (unreachable = false)
        public static bool RefusedNotCustom(string? gameId, string currentGameId, bool isCustomGame)
            => gameId != null && gameId != currentGameId && !isCustomGame;
    }
}
