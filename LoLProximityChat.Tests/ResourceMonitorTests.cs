using LoLProximityChat.Server.Services;

namespace LoLProximityChat.Tests;

public class ResourceMonitorTests
{
    [Fact]
    public void Reads_total_and_available_memory_from_meminfo()
    {
        var text = "MemTotal:       16314508 kB\nMemFree:         1000000 kB\nMemAvailable:   12000000 kB\n";
        Assert.Equal((16314508L * 1024, 12000000L * 1024), ResourceMonitor.ParseMeminfo(text));
        Assert.Equal((null, null), ResourceMonitor.ParseMeminfo("nothing here"));
    }

    [Fact]
    public void Reads_the_three_load_averages()
    {
        Assert.Equal([0.52, 0.58, 0.59], ResourceMonitor.ParseLoadavg("0.52 0.58 0.59 1/389 12345\n"));
        Assert.Null(ResourceMonitor.ParseLoadavg("garbage"));
    }

    [Fact]
    public void Reads_the_server_process()
    {
        var r = new ResourceMonitor().Read();
        Assert.True(r.Server.MemoryBytes > 0 && r.Server.MemoryLimitBytes > 0 && r.Server.Cores > 0);
    }
}
