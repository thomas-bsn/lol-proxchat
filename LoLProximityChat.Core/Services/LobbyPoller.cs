using System.Diagnostics;
using System.Net.Http.Headers;

namespace LoLProximityChat.Core.Services
{
    // Members = Riot IDs ("GameName#TAG") of the humans in the custom lobby, local player included.
    public record LobbyState(string LocalName, List<string> Members);

    // Reads the custom lobby from the League client API (LCU), so the room is joined before the game loads.
    public class LobbyPoller : IDisposable
    {
        private const int    PollIntervalMs  = 2000;
        private const string DefaultLockfile = @"C:\Riot Games\League of Legends\lockfile";

        // The LCU serves a self-signed Riot certificate on 127.0.0.1
        private static readonly HttpClient _http = new(new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
        })
        {
            Timeout = TimeSpan.FromSeconds(2)
        };

        private readonly Dictionary<string, string> _riotIdByPuuid = new();
        private CancellationTokenSource? _cts;

        // null = no custom lobby (client closed, not in a lobby, queue lobby, names not resolved yet)
        public event Action<LobbyState?>? OnLobbyChanged;

        // Why the last poll found a room or not, for Diagnostics (technical, not translated)
        public string Status { get; private set; } = "—";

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
                LobbyState? lobby = null;
                try { lobby = await FetchLobbyAsync(); }
                catch (Exception ex) { Status = $"LCU error: {ex.GetBaseException().Message}"; } // client closed or restarting
                OnLobbyChanged?.Invoke(lobby);

                await Task.Delay(PollIntervalMs, ct).ConfigureAwait(false);
            }
        }

        private async Task<LobbyState?> FetchLobbyAsync()
        {
            var lockfile = LockfilePath();
            if (!File.Exists(lockfile)) { Status = $"League client not found (no {lockfile})"; return null; }
            if (LcuLobby.ParseLockfile(ReadShared(lockfile)) is not var (port, password)) { Status = "unreadable lockfile"; return null; }

            var baseUrl = $"https://127.0.0.1:{port}";
            var auth = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes($"riot:{password}")));

            async Task<string?> Get(string path)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + path);
                req.Headers.Authorization = auth;
                using var res = await _http.SendAsync(req);
                return res.IsSuccessStatusCode ? await res.Content.ReadAsStringAsync() : null; // 404 = no lobby
            }

            if (await Get("/lol-lobby/v2/lobby") is not { } lobbyJson) { Status = "no lobby"; return null; }
            if (LcuLobby.ParseMembers(lobbyJson) is not { } members) { Status = "not a custom lobby"; return null; }

            var names = new List<string>();
            foreach (var m in members)
            {
                var name = m.RiotId;
                // shortcut: lookup used only if lobby members lack gameName/tagLine, unverified on a real client
                if (name == "" && m.Puuid != "" && !_riotIdByPuuid.TryGetValue(m.Puuid, out name!))
                {
                    name = await Get($"/lol-summoner/v2/summoners/puuid/{m.Puuid}") is { } s ? LcuLobby.RiotIdOf(s) : "";
                    if (name != "") _riotIdByPuuid[m.Puuid] = name;
                }
                if (string.IsNullOrEmpty(name)) { Status = $"no Riot ID for lobby member {m.Puuid}"; return null; } // an unknown name would give a different room than in game
                names.Add(name);
            }

            var local = await Get("/lol-summoner/v1/current-summoner") is { } me ? LcuLobby.RiotIdOf(me) : "";
            if (local == "") { Status = "no Riot ID for the current summoner"; return null; }
            Status = $"custom, {names.Count} player(s): {string.Join(", ", names)}";
            return new LobbyState(local, names);
        }

        // The lockfile sits next to LeagueClient.exe
        private static string LockfilePath()
        {
            var path = DefaultLockfile;
            foreach (var p in Process.GetProcessesByName("LeagueClient"))
            {
                try { path = Path.Combine(Path.GetDirectoryName(p.MainModule!.FileName)!, "lockfile"); }
                catch { /* access denied: keep the default install path */ }
                finally { p.Dispose(); }
            }
            return path;
        }

        // The client keeps the lockfile open, hence FileShare.ReadWrite
        private static string ReadShared(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        public void Dispose() => Stop();
    }
}
