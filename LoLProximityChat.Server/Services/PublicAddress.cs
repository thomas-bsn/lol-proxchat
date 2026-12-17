namespace LoLProximityChat.Server.Services
{
    // The box's public IPv4, for the TURN addresses given to players when TURN_HOST / TURN_URLS are not set (#44).
    // Asked to Cloudflare at start, then every hour (a home box's IP can change). Only Cloudflare sees the request.
    public class PublicAddress(ILogger<PublicAddress> logger) : BackgroundService
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
        public string? Current { get; private set; }

        protected override async Task ExecuteAsync(CancellationToken stop)
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    // 1.1.1.1, an IPv4 literal: the answer is our IPv4 even if the box also has IPv6
                    var ip = ParseTrace(await Http.GetStringAsync("https://1.1.1.1/cdn-cgi/trace", stop));
                    if (ip != null && ip != Current) logger.LogInformation("Public IP for TURN: {Ip}", ip);
                    Current = ip ?? Current;
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    logger.LogWarning("Public IP not found, TURN keeps {Ip}: {Error}", Current ?? "none", ex.Message);
                }
                // retry soon while unknown
                await Task.Delay(Current == null ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(1), stop).ContinueWith(_ => { });
            }
        }

        // "fl=...\nip=203.0.113.7\nts=..." -> "203.0.113.7"
        public static string? ParseTrace(string text) =>
            text.Split('\n').FirstOrDefault(l => l.StartsWith("ip="))?[3..].Trim() is { Length: > 0 } ip
            && System.Net.IPAddress.TryParse(ip, out _) ? ip : null;
    }
}
