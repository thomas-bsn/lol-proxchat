using System.Text.Json;

namespace LoLProximityChat.Core.Services
{
    // How to reach the running client's API, and where League is installed
    public record LeagueClientInfo(int Port, string Token, string InstallDirectory);

    // RiotId is "" when the lobby entry has no gameName/tagLine: resolve it from the puuid. IconId: summonerIconId, if any.
    public record LobbyMember(string RiotId, string Puuid, int? IconId);

    // Parsing of the League client API (LCU) answers. HTTP lives in LobbyPoller.
    public static class LcuLobby
    {
        // lockfile = "LeagueClient:<pid>:<port>:<password>:<protocol>"
        public static (int Port, string Password)? ParseLockfile(string text)
        {
            var parts = text.Trim().Split(':');
            return parts.Length >= 5 && int.TryParse(parts[2], out var port) ? (port, parts[3]) : null;
        }

        // LeagueClientUx.exe's command line: "--app-port=…" "--remoting-auth-token=…" "--install-directory=…".
        // Works wherever League is installed, unlike the default lockfile path.
        public static LeagueClientInfo? ParseCommandLine(string commandLine)
        {
            string Arg(string name) => System.Text.RegularExpressions.Regex.Match(commandLine,
                $@"(?<![\w-])--{name}=([^""]+?)(?=""|\s--|$)") is { Success: true } m ? m.Groups[1].Value.Trim() : "";
            return int.TryParse(Arg("app-port"), out var port) && Arg("remoting-auth-token") is { Length: > 0 } token
                ? new LeagueClientInfo(port, token, Arg("install-directory"))
                : null;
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
                .Select(m => new LobbyMember(RiotIdOf(m), Str(m, "puuid"), Int(m, "summonerIconId")))
                .ToList();
        }

        // GET /lol-gameflow/v1/session → gameData.isCustomGame. Absent, not true or unreadable = not a custom game.
        public static bool IsCustomGame(string sessionJson)
        {
            try
            {
                using var doc = JsonDocument.Parse(sessionJson);
                return doc.RootElement.TryGetProperty("gameData", out var data) && data.ValueKind == JsonValueKind.Object
                    && data.TryGetProperty("isCustomGame", out var custom) && custom.ValueKind == JsonValueKind.True;
            }
            catch (JsonException) { return false; }
        }

        // A lobby member or GET /lol-summoner/v2/summoners/puuid/{puuid} → "GameName#TAG", or "".
        public static string RiotIdOf(string summonerJson)
        {
            using var doc = JsonDocument.Parse(summonerJson);
            return RiotIdOf(doc.RootElement);
        }

        // GET /lol-summoner/v1/current-summoner → its profileIconId, or null
        public static int? ProfileIconOf(string summonerJson)
        {
            using var doc = JsonDocument.Parse(summonerJson);
            return Int(doc.RootElement, "profileIconId");
        }

        private static string RiotIdOf(JsonElement e)
        {
            var (name, tag) = (Str(e, "gameName"), Str(e, "tagLine"));
            return name != "" && tag != "" ? $"{name}#{tag}" : "";
        }

        private static int? Int(JsonElement e, string prop)
            => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

        private static string Str(JsonElement e, string prop)
            => e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    }
}
