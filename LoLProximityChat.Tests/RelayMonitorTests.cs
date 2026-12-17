using LoLProximityChat.Server.Services;

namespace LoLProximityChat.Tests;

public class RelayMonitorTests
{
    const string Metrics = """
        # HELP turn_packet_processed Packets processed
        turn_packet_processed 8862
        turn_packet_processed_extra 5
        turn_total_allocations{type="UDP",protocol="udp",family="ipv4"} 10
        turn_total_allocations{type="TCP",protocol="tcp",family="ipv4"} 2
        """;

    [Fact]
    public void Sums_a_metric_over_its_labels_and_ignores_longer_names()
    {
        Assert.Equal(8862, RelayMonitor.Sum(Metrics, "turn_packet_processed"));
        Assert.Equal(12, RelayMonitor.Sum(Metrics, "turn_total_allocations"));
        Assert.Null(RelayMonitor.Sum(Metrics, "turn_missing"));
    }

    [Fact]
    public async Task No_metrics_address_no_relay_card()
    {
        Assert.Null(await new RelayMonitor(null, TimeProvider.System).ReadAsync());
    }

    [Fact]
    public async Task A_relay_that_does_not_answer_is_reported_unreachable()
    {
        var stats = await new RelayMonitor("http://127.0.0.1:1/metrics", TimeProvider.System).ReadAsync();
        Assert.Equal(new RelayStats(false, null, null), stats);
    }
}
