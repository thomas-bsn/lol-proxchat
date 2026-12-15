using LoLProximityChat.Core.Models;

namespace LoLProximityChat.Core.Services
{
    public static class GameRoom
    {
        // null = not ready to join yet. Solo (Practice Tool) is allowed.
        public static string? TryGetGameId(List<PlayerInfo> players, string localPlayerName)
        {
            if (players.Count == 0 || localPlayerName == "")
                return null;

            var names = players.Select(p => p.SummonerName).OrderBy(n => n, StringComparer.Ordinal);
            var key = string.Join("_", names);
            var bytes = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(key));
            return Convert.ToHexString(bytes)[..8];
        }
    }
}
