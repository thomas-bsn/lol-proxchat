using System.Diagnostics;

namespace LoLProximityChat.Server.Services
{
    public record ProcessResources(double CpuPercentOfOneCore, int Cores, long MemoryBytes, long MemoryLimitBytes, int Threads, long GcHeapBytes, int[] GcCollections);
    // null fields: the host hides them (or not Linux)
    public record MachineResources(long? MemoryTotalBytes, long? MemoryAvailableBytes, double[]? LoadAverage, int Cores);
    public record Resources(ProcessResources Server, MachineResources Machine);

    // Measured 2026-12-16, Release on a laptop (WSL): 20 FakePlayers in 2 rooms of 10, 1 position/s each
    // → 20 positions/s, 200 volume messages/s, 3-5 % of one core, 135 MB of RAM. A real app sends ~4 positions/s:
    // 1 000 players would be ~4 000 positions/s, about 8 cores at this rate. Each position recomputes its whole room (10 players).
    public class ResourceMonitor
    {
        private readonly object _lock = new();
        private (DateTime at, TimeSpan cpu) _last = (DateTime.UtcNow, Process.GetCurrentProcess().TotalProcessorTime);
        private double _cpuPercent;

        public Resources Read()
        {
            using var process = Process.GetCurrentProcess();
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                var elapsed = now - _last.at;
                if (elapsed >= TimeSpan.FromSeconds(1)) // two reads in a row would divide by almost nothing
                {
                    _cpuPercent = Math.Round((process.TotalProcessorTime - _last.cpu) / elapsed * 100, 1);
                    _last = (now, process.TotalProcessorTime);
                }
            }
            var gc = GC.GetGCMemoryInfo();
            var server = new ProcessResources(_cpuPercent, Environment.ProcessorCount, process.WorkingSet64,
                gc.TotalAvailableMemoryBytes, // the container's limit (mem_limit) when there is one
                process.Threads.Count, GC.GetTotalMemory(false),
                [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)]);

            var meminfo = TryRead("/proc/meminfo") is { } m ? ParseMeminfo(m) : (null, null);
            var machine = new MachineResources(meminfo.total, meminfo.available,
                TryRead("/proc/loadavg") is { } l ? ParseLoadavg(l) : null, Environment.ProcessorCount);
            return new Resources(server, machine);
        }

        private static string? TryRead(string path)
        {
            try { return File.ReadAllText(path); }
            catch (Exception) { return null; }
        }

        // "MemTotal:       16314508 kB"
        public static (long? total, long? available) ParseMeminfo(string text)
        {
            long? Field(string name) => text.Split('\n').FirstOrDefault(l => l.StartsWith(name + ":")) is { } line
                && long.TryParse(line[(name.Length + 1)..].Replace("kB", "").Trim(), out var kb) ? kb * 1024 : null;
            return (Field("MemTotal"), Field("MemAvailable"));
        }

        // "0.52 0.58 0.59 1/389 12345"
        public static double[]? ParseLoadavg(string text)
        {
            var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return null;
            var values = parts.Take(3).Select(p => double.TryParse(p, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : double.NaN).ToArray();
            return values.Any(double.IsNaN) ? null : values;
        }
    }
}
