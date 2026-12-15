using System.Text.Json;

namespace LoLProximityChat.Core.Services
{
    // RiotId is "" when the lobby entry has no gameName/tagLine: resolve it from the puuid.
    public record LobbyMember(string RiotId, string Puuid);

    // Parsing of the League client API (LCU) answers. HTTP lives in LobbyPoller.
    public static class LcuLobby
    {
        // lockfile = "LeagueClient:<pid>:<port>:<password>:<protocol>"
        public static (int Port, string Password)? ParseLockfile(string text)
        {
            var parts = text.Trim().Split(':');
            return parts.Length >= 5 && int.TryParse(parts[2], out var port) ? (port, parts[3]) : null;
        }

        // GET /lol-lobby/v2/lobby. null = not a custom lobby. members holds the humans only.
        public static List<LobbyMember>? ParseMembers(string lobbyJson)
        {
            using var doc = JsonDocument.Parse(lobbyJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("gameConfig", out var config)
                || !config.TryGetProperty("isCustom", out var custom) || custom.ValueKind != JsonValueKind.True
                || !root.TryGetProperty("members", out var members))
                return null;

            return members.EnumerateArray()
                .Select(m => new LobbyMember(RiotIdOf(m), Str(m, "puuid")))
                .ToList();
        }

        // A lobby member or GET /lol-summoner/v2/summoners/puuid/{puuid} → "GameName#TAG", or "".
        public static string RiotIdOf(string summonerJson)
        {
            using var doc = JsonDocument.Parse(summonerJson);
            return RiotIdOf(doc.RootElement);
        }

        private static string RiotIdOf(JsonElement e)
        {
            var (name, tag) = (Str(e, "gameName"), Str(e, "tagLine"));
            return name != "" && tag != "" ? $"{name}#{tag}" : "";
        }

        private static string Str(JsonElement e, string prop)
            => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    }
}
