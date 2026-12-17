using System.Security.Cryptography;
using System.Text;

namespace LoLProximityChat.Server.Services
{
    // ICE servers for the voice (#44): STUN for everyone, plus the coturn relay for strict NATs.
    // Port of LoLProxChat server/src/turn.ts generateTurnCredentials (coturn use-auth-secret / TURN REST scheme):
    // username "<unix expiry>:riftvoice", credential = base64(HMAC-SHA1(secret, username)), valid one day.
    public class TurnCredentials
    {
        public record IceServer(List<string> Urls, string? Username = null, string? Credential = null);

        private static readonly IceServer Stun = new(new() { "stun:stun.l.google.com:19302" });
        private static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

        private readonly string? _secret;
        private readonly List<string> _turnUrls;
        private readonly Func<string?> _host;
        private readonly TimeProvider _time;

        // turnUrls: comma-separated, e.g. "turn:host:3478?transport=udp,turn:host:3478?transport=tcp".
        // Empty: coturn's default port on host(), e.g. TURN_HOST or the box's public IP found by PublicAddress.
        public TurnCredentials(string? secret, string? turnUrls, TimeProvider? time = null, Func<string?>? host = null)
        {
            _secret = string.IsNullOrEmpty(secret) ? null : secret;
            _turnUrls = (turnUrls ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            _host = host ?? (() => null);
            _time = time ?? TimeProvider.System;
        }

        public List<IceServer> IceServers()
        {
            var urls = _turnUrls.Count > 0 ? _turnUrls
                : _host() is { Length: > 0 } h ? new() { $"turn:{h}:3478?transport=udp", $"turn:{h}:3478?transport=tcp" }
                : null;
            if (_secret is null || urls is null) return new() { Stun };
            var username = $"{(_time.GetUtcNow() + Lifetime).ToUnixTimeSeconds()}:riftvoice";
            var credential = Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(_secret), Encoding.UTF8.GetBytes(username)));
            return new() { Stun, new(urls, username, credential) };
        }
    }
}
