using System.Globalization;

namespace LoLProximityChat.Server.Services
{
    // Reachable false: coturn did not answer (stopped, no TURN_SECRET). Rates null until two reads a second apart.
    public record RelayStats(bool Reachable, double? PacketsPerSecond, long? Allocations);

    // The TURN relay's traffic (#44), from coturn's Prometheus metrics (TURN_METRICS_URL, see docker-compose).
    // coturn 4.19 only publishes byte counts when a session ends: packets processed is the live measure
    // (one relayed voice is ~50 packets/s each way).
    public class RelayMonitor(string? metricsUrl, TimeProvider time)
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };
        private readonly object _lock = new();
        private (DateTimeOffset at, double packets)? _last;
        private double? _rate;

        public async Task<RelayStats?> ReadAsync()
        {
            if (string.IsNullOrEmpty(metricsUrl)) return null; // no relay configured: no card
            string text;
            try { text = await Http.GetStringAsync(metricsUrl); }
            catch (Exception) { return new RelayStats(false, null, null); }

            var packets = Sum(text, "turn_packet_processed");
            var allocations = Sum(text, "turn_total_allocations");
            lock (_lock)
            {
                var now = time.GetUtcNow();
                if (packets is { } p && (_last is not { } last || now - last.at >= TimeSpan.FromSeconds(1)))
                {
                    if (_last is { } prev) _rate = Math.Round(Math.Max(0, p - prev.packets) / (now - prev.at).TotalSeconds, 1);
                    _last = (now, p);
                }
                return new RelayStats(true, _rate, allocations is { } a ? (long)a : null);
            }
        }

        // Prometheus text: "name{labels} value" lines, summed over labels; null when the metric is absent
        public static double? Sum(string text, string name)
        {
            double? total = null;
            foreach (var line in text.Split('\n'))
            {
                if (!line.StartsWith(name) || line.Length == name.Length || (line[name.Length] != ' ' && line[name.Length] != '{')) continue;
                if (double.TryParse(line[(line.LastIndexOf(' ') + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                    total = (total ?? 0) + v;
            }
            return total;
        }
    }
}
