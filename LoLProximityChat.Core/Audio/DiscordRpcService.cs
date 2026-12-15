using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace LoLProximityChat.Core.Audio
{
    // Avatar is the hash Discord gives (null = default avatar)
    public record DiscordUser(string Id, string Username, string? Avatar);

    public class DiscordRpcService : IDisposable
    {
        public Dictionary<string, string> VoiceMembers { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
        public event Action<Dictionary<string, string>>? OnVoiceMembersChanged;

        private readonly string _clientId;
        private readonly string _serverUrl;
        private NamedPipeClientStream? _pipe;
        private CancellationTokenSource? _cts;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private bool _authorized = false;
        private bool _ready;         // Discord sent READY on the current pipe
        private bool _linkRequested; // the user clicked "Link Discord": the AUTHORIZE popup may show

        // Last known state of the Discord link: a resource key the app translates, plus the raw error if any
        public string Status { get; private set; } = "DiscordNotConnected";
        public string StatusDetail { get; private set; } = "";
        private void SetStatus(string key, string detail = "") { StatusDetail = detail; Status = key; }
        public bool IsPipeConnected => _pipe?.IsConnected == true;
        public bool IsAuthorized => _authorized;

        // The Discord account the app is linked to, known once AUTHENTICATE succeeds
        public DiscordUser? CurrentUser { get; private set; }

        // Raised when the account gets linked or unlinked (AccessToken / CurrentUser changed)
        public event Action? OnLinkChanged;

        public string? FindVoiceUserId(string discordUsername)
            => VoiceMembers.TryGetValue(discordUsername, out var id) ? id : null;

        // Voice members talking right now (Discord SPEAKING_START/STOP); the event runs on the pipe thread
        private readonly HashSet<string> _speaking = new();
        public event Action<string, bool>? OnSpeakingChanged;
        public bool IsSpeaking(string userId) { lock (_speaking) return _speaking.Contains(userId); }

        // Avatar hash by user id, from the last voice_states (null = default avatar)
        private Dictionary<string, string?> _voiceAvatars = new();

        public DiscordUser? FindVoiceUser(string discordUsername)
            => VoiceMembers.FirstOrDefault(m => string.Equals(m.Key, discordUsername, StringComparison.OrdinalIgnoreCase)) is { Value: not null } m
                ? new DiscordUser(m.Value, m.Key, _voiceAvatars.GetValueOrDefault(m.Value))
                : null;
        private string? _currentChannelId = null;

        // Token of the linked account, saved by the app so the Discord popup shows only once
        public string? AccessToken { get; private set; }

        public DiscordRpcService(string clientId, string serverUrl, string? accessToken = null)
        {
            _clientId   = clientId;
            _serverUrl  = serverUrl;
            AccessToken = accessToken;
        }

        public async Task ConnectAsync()
        {
            if (IsPipeConnected) return; // sinon nouveau pipe, 2e boucle de lecture et re-popup AUTHORIZE
            _ready = false;
            _cts?.Cancel();
            _pipe?.Dispose();
            _cts = new CancellationTokenSource();

            for (int i = 0; i <= 9; i++)
            {
                try
                {
                    _pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}",
                        PipeDirection.InOut, PipeOptions.Asynchronous);
                    await _pipe.ConnectAsync(1000);
                    Console.WriteLine($"[DISCORD RPC] Connecté sur discord-ipc-{i}");
                    break;
                }
                catch
                {
                    _pipe?.Dispose();
                    _pipe = null;
                }
            }

            if (_pipe == null)
            {
                Console.WriteLine("[DISCORD RPC] Discord non trouvé");
                SetStatus("DiscordNotFound");
                return;
            }

            SetStatus("DiscordWaitingAuth");

            await HandshakeAsync();
            _ = ReadLoopAsync(_cts.Token);
        }

        // "Link Discord": shows Discord's authorization popup (now if Discord is ready, else on READY)
        public async Task LinkAsync()
        {
            _linkRequested = true;
            SetStatus("DiscordWaitingAuth"); // forget the last attempt's failure: the app shows this one's outcome
            if (_ready && AccessToken == null) await AuthorizeAsync();
            else await ConnectAsync();
        }

        // Settings > Unlink: forget the account; volumes stop being changed until linked again
        public void Unlink()
        {
            AccessToken    = null;
            CurrentUser    = null;
            _authorized    = false;
            _linkRequested = false;
            OnLinkChanged?.Invoke();
        }

        private async Task HandshakeAsync()
            => await WriteFrameAsync(0, new { v = 1, client_id = _clientId });

        private async Task AuthorizeAsync()
            => await WriteFrameAsync(1, new
            {
                cmd  = "AUTHORIZE",
                args = new { client_id = _clientId, scopes = new[] { "rpc", "rpc.voice.read" } },
                nonce = Guid.NewGuid().ToString()
            });

        private async Task AuthenticateAsync(string accessToken)
            => await WriteFrameAsync(1, new
            {
                cmd  = "AUTHENTICATE",
                args = new { access_token = accessToken },
                nonce = Guid.NewGuid().ToString()
            });

        private async Task GetVoiceChannelAsync()
        {
            if (!_authorized) return;
            await WriteFrameAsync(1, new
            {
                cmd   = "GET_SELECTED_VOICE_CHANNEL",
                args  = new { },
                nonce = Guid.NewGuid().ToString()
            });
        }

        // Subscribe aux events d'un channel spécifique
        private async Task SubscribeToChannelAsync(string channelId)
        {
            foreach (var evt in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP" })
            {
                await WriteFrameAsync(1, new
                {
                    cmd  = "SUBSCRIBE",
                    evt,
                    args = new { channel_id = channelId },
                    nonce = Guid.NewGuid().ToString()
                });
            }
            Console.WriteLine($"[DISCORD RPC] Subscribed à channel {channelId}");
        }

        // Unsubscribe de l'ancien channel avant d'en rejoindre un nouveau
        private async Task UnsubscribeFromChannelAsync(string channelId)
        {
            foreach (var evt in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP" })
            {
                await WriteFrameAsync(1, new
                {
                    cmd  = "UNSUBSCRIBE",
                    evt,
                    args = new { channel_id = channelId },
                    nonce = Guid.NewGuid().ToString()
                });
            }
        }

        // Subscribe à VOICE_CHANNEL_SELECT — pas besoin de channelId
        private async Task SubscribeToChannelSelectAsync()
            => await WriteFrameAsync(1, new
            {
                cmd   = "SUBSCRIBE",
                evt   = "VOICE_CHANNEL_SELECT",
                nonce = Guid.NewGuid().ToString()
            });

        // Volumes Discord reports per user (0–200), and the ones they had before we first changed them
        private Dictionary<string, int> _reportedVolumes = new();
        private readonly Dictionary<string, int> _originalVolumes = new();
        // Last volume sent per user: the server sends ~4.5 updates/s per player, most of them unchanged
        private readonly Dictionary<string, int> _sentVolumes = new();
        // Server updates and resets come from several threads: one at a time, in arrival order (async waiters are FIFO)
        private readonly SemaphoreSlim _volumeLock = new(1, 1);

        public async Task SetUserVolumeAsync(string userId, float volume)
        {
            if (!_authorized) return;
            var discordVolume = (int)Math.Clamp(volume * 100f, 0, 100);
            await _volumeLock.WaitAsync();
            try
            {
                _originalVolumes.TryAdd(userId, _reportedVolumes.GetValueOrDefault(userId, 100));
                if (_sentVolumes.TryGetValue(userId, out var sent) && sent == discordVolume) return;
                await SendVolumeAsync(userId, discordVolume);
                _sentVolumes[userId] = discordVolume;
            }
            finally { _volumeLock.Release(); }
        }

        // End of game / test / app close: give back each changed user's original volume (or 100 %)
        public async Task ResetVolumesAsync(bool restoreOriginal)
        {
            if (!_authorized) return; // keep the originals until Discord is back
            await _volumeLock.WaitAsync();
            try
            {
                foreach (var (userId, original) in _originalVolumes)
                    await SendVolumeAsync(userId, restoreOriginal ? original : 100);
                _originalVolumes.Clear();
                _sentVolumes.Clear();
            }
            finally { _volumeLock.Release(); }
        }

        private async Task SendVolumeAsync(string userId, int discordVolume)
        {
            await WriteFrameAsync(1, new
            {
                cmd  = "SET_USER_VOICE_SETTINGS",
                args = new { user_id = userId, volume = discordVolume },
                nonce = Guid.NewGuid().ToString()
            });
            Console.WriteLine($"[DISCORD RPC] Volume {userId} → {discordVolume}");
        }

        private async Task ReadLoopAsync(CancellationToken ct)
        {
            var header = new byte[8];
            while (!ct.IsCancellationRequested && _pipe?.IsConnected == true)
            {
                try
                {
                    int read = 0;
                    while (read < 8)
                        read += await _pipe.ReadAsync(header, read, 8 - read, ct);

                    int opcode = BitConverter.ToInt32(header, 0);
                    int length = BitConverter.ToInt32(header, 4);

                    var body = new byte[length];
                    read = 0;
                    while (read < length)
                        read += await _pipe.ReadAsync(body, read, length - read, ct);

                    var json = Encoding.UTF8.GetString(body);
                    Console.WriteLine($"[DISCORD RPC] ← {json[..Math.Min(json.Length, 200)]}");
                    await HandleMessageAsync(json);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DISCORD RPC] Read error: {ex.Message}");
                    SetStatus("DiscordPipeClosed", ex.Message);
                    break;
                }
            }
        }

        internal async Task HandleMessageAsync(string json)
        {
            try
            {
                var doc    = JsonDocument.Parse(json);
                var root   = doc.RootElement;

                if (!root.TryGetProperty("cmd", out var cmd)) return;
                var cmdStr = cmd.GetString();

                // READY → demande autorisation
                if (cmdStr == "DISPATCH" &&
                    root.TryGetProperty("evt", out var evt) &&
                    evt.GetString() == "READY")
                {
                    _ready = true;
                    if (AccessToken != null)
                        await AuthenticateAsync(AccessToken);
                    else if (_linkRequested)
                    {
                        Console.WriteLine("[DISCORD RPC] Ready → autorisation...");
                        await AuthorizeAsync();
                    }
                    return;
                }

                // AUTHORIZE → échange code contre token
                if (cmdStr == "AUTHORIZE")
                {
                    if (root.TryGetProperty("evt", out var authEvt) &&
                        authEvt.GetString() == "ERROR")
                    {
                        Console.WriteLine("[DISCORD RPC] Autorisation refusée");
                        SetStatus("DiscordAuthDenied", ErrorMessage(root));
                        return;
                    }

                    var code = root.GetProperty("data").GetProperty("code").GetString();
                    if (code is null) return;

                    Console.WriteLine("[DISCORD RPC] Code reçu → échange token...");
                    var token = await ExchangeCodeAsync(code);
                    if (token is null) return;

                    AccessToken = token;
                    await AuthenticateAsync(token);
                    return;
                }

                // AUTHENTICATE → on est authentifié
                if (cmdStr == "AUTHENTICATE")
                {
                    if (root.TryGetProperty("evt", out var authEvt2) &&
                        authEvt2.GetString() == "ERROR")
                    {
                        Console.WriteLine("[DISCORD RPC] Authentification échouée");
                        SetStatus("DiscordAuthFailed", ErrorMessage(root));
                        if (AccessToken == null) return;
                        AccessToken = null;
                        OnLinkChanged?.Invoke();
                        // saved token expired (Discord tokens last 7 days): ask again, once
                        if (!_linkRequested) await LinkAsync();
                        return;
                    }

                    Console.WriteLine("[DISCORD RPC] Authentifié ✓");
                    _authorized = true;
                    await _volumeLock.WaitAsync(); // new pipe: Discord may not have what we sent before
                    try { _sentVolumes.Clear(); } finally { _volumeLock.Release(); }
                    SetStatus("DiscordAuthorized");
                    if (root.TryGetProperty("data", out var authData) && authData.TryGetProperty("user", out var me))
                        CurrentUser = new DiscordUser(
                            me.GetProperty("id").GetString() ?? "",
                            me.GetProperty("username").GetString() ?? "",
                            me.TryGetProperty("avatar", out var avatar) ? avatar.GetString() : null);
                    OnLinkChanged?.Invoke();

                    // Subscribe à VOICE_CHANNEL_SELECT pour détecter les changements de channel
                    await SubscribeToChannelSelectAsync();
                    // Récupère le channel actuel
                    await GetVoiceChannelAsync();
                    return;
                }

                if (!_authorized) return;

                // Réponse GET_SELECTED_VOICE_CHANNEL
                if (cmdStr == "GET_SELECTED_VOICE_CHANNEL")
                {
                    if (!root.TryGetProperty("data", out var data)) return;

                    if (data.ValueKind == JsonValueKind.Null)
                    {
                        Console.WriteLine("[DISCORD RPC] Pas dans un channel vocal");
                        lock (_speaking) _speaking.Clear();
                        VoiceMembers = new(StringComparer.OrdinalIgnoreCase);
                        OnVoiceMembersChanged?.Invoke(VoiceMembers);
                        return;
                    }

                    var channelId = data.GetProperty("id").GetString()!;

                    // Si on change de channel, unsubscribe de l'ancien
                    if (_currentChannelId != null && _currentChannelId != channelId)
                        await UnsubscribeFromChannelAsync(_currentChannelId);

                    // Subscribe au nouveau channel si différent
                    if (_currentChannelId != channelId)
                    {
                        _currentChannelId = channelId;
                        await SubscribeToChannelAsync(channelId);
                    }

                    ParseVoiceMembers(data);
                    return;
                }

                // VOICE_CHANNEL_SELECT — l'utilisateur a changé de channel
                if (cmdStr == "DISPATCH" &&
                    root.TryGetProperty("evt", out var evt2) &&
                    evt2.GetString() == "VOICE_CHANNEL_SELECT")
                {
                    Console.WriteLine("[DISCORD RPC] Changement de channel → refresh...");
                    await GetVoiceChannelAsync();
                    return;
                }

                // Events voice state dans le channel actuel
                if (cmdStr == "DISPATCH" &&
                    root.TryGetProperty("evt", out var evt3))
                {
                    var evtName = evt3.GetString();
                    if (evtName is "SPEAKING_START" or "SPEAKING_STOP" &&
                        root.GetProperty("data").GetProperty("user_id").GetString() is { } speakerId)
                    {
                        var talking = evtName == "SPEAKING_START";
                        lock (_speaking) { if (talking) _speaking.Add(speakerId); else _speaking.Remove(speakerId); }
                        OnSpeakingChanged?.Invoke(speakerId, talking);
                        return;
                    }
                    if (evtName is "VOICE_STATE_CREATE" or "VOICE_STATE_UPDATE" or "VOICE_STATE_DELETE")
                        await GetVoiceChannelAsync();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DISCORD RPC] Parse error: {ex.Message}");
            }
        }

        private static string ErrorMessage(JsonElement root)
            => root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object &&
               d.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";

        private async Task<string?> ExchangeCodeAsync(string code)
        {
            try
            {
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                var payload    = JsonSerializer.Serialize(new { code });
                var content    = new System.Net.Http.StringContent(
                    payload, Encoding.UTF8, "application/json");
                var response   = await http.PostAsync(
                    $"{_serverUrl}/auth/discord/token", content);

                if (!response.IsSuccessStatusCode)
                {
                    Console.WriteLine($"[DISCORD RPC] Échange token échoué: {response.StatusCode}");
                    SetStatus("DiscordTokenFailed", $"HTTP {(int)response.StatusCode}");
                    return null;
                }

                var json  = await response.Content.ReadAsStringAsync();
                var doc   = JsonDocument.Parse(json);
                var token = doc.RootElement.GetProperty("access_token").GetString();
                Console.WriteLine("[DISCORD RPC] Token obtenu ✓");
                return token;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DISCORD RPC] ExchangeCode erreur: {ex.Message}");
                SetStatus("DiscordServerUnreachable", ex.Message); // no answer at all: server down or wrong URL
                return null;
            }
        }

        private void ParseVoiceMembers(JsonElement channelData)
        {
            var members = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var avatars = new Dictionary<string, string?>();
            var volumes = new Dictionary<string, int>();

            if (channelData.TryGetProperty("voice_states", out var states))
            {
                foreach (var state in states.EnumerateArray())
                {
                    if (!state.TryGetProperty("user", out var user)) continue;
                    var id       = user.GetProperty("id").GetString()       ?? "";
                    var username = user.GetProperty("username").GetString() ?? "";
                    if (id != "" && username != "")
                        members[username] = id;
                    if (user.TryGetProperty("avatar", out var avatar) && avatar.ValueKind == JsonValueKind.String)
                        avatars[id] = avatar.GetString();
                    if (id != "" && state.TryGetProperty("volume", out var vol) && vol.TryGetDouble(out var v))
                        volumes[id] = (int)Math.Round(v);
                }
            }

            _voiceAvatars = avatars;
            VoiceMembers = members;
            lock (_speaking) _speaking.IntersectWith(members.Values); // left while talking: no SPEAKING_STOP
            _reportedVolumes = volumes;
            OnVoiceMembersChanged?.Invoke(members);
            Console.WriteLine($"[DISCORD RPC] {members.Count} membres : {string.Join(", ", members.Keys)}");
        }

        private async Task WriteFrameAsync(int opcode, object payload)
        {
            if (_pipe == null || !_pipe.IsConnected) return;

            var body   = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
            var header = new byte[8];
            BitConverter.GetBytes(opcode).CopyTo(header, 0);
            BitConverter.GetBytes(body.Length).CopyTo(header, 4);

            await _writeLock.WaitAsync();
            try
            {
                await _pipe.WriteAsync(header);
                await _pipe.WriteAsync(body);
                await _pipe.FlushAsync();
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public void Dispose()
        {
            _cts?.Cancel();
            _pipe?.Dispose();
            _writeLock.Dispose();
        }
    }
}