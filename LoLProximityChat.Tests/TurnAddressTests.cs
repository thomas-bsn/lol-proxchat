using LoLProximityChat.Server.Services;

namespace LoLProximityChat.Tests;

// The relay's address without TURN_HOST: the box's public IP, found by the server (#44)
public class TurnAddressTests
{
    [Fact]
    public void Reads_the_ip_from_cloudflares_trace()
    {
        Assert.Equal("203.0.113.7", PublicAddress.ParseTrace("fl=533f102\nh=1.1.1.1\nip=203.0.113.7\nts=1797472910.000\n"));
        Assert.Null(PublicAddress.ParseTrace("fl=533f102\nip=not-an-ip\n"));
        Assert.Null(PublicAddress.ParseTrace("<html>error</html>"));
    }

    [Fact]
    public void Without_turn_urls_the_relay_is_on_the_found_host()
    {
        string? ip = "203.0.113.7";
        var turn = new TurnCredentials("s3cret", null, new ManualTime(), () => ip);

        Assert.Equal(new[] { "turn:203.0.113.7:3478?transport=udp", "turn:203.0.113.7:3478?transport=tcp" },
            turn.IceServers().Single(s => s.Username is not null).Urls);

        ip = null; // not found yet: STUN only rather than a relay nobody can reach
        Assert.All(turn.IceServers(), s => Assert.Null(s.Username));
    }

    [Fact]
    public void Turn_urls_win_over_the_found_host()
    {
        var turn = new TurnCredentials("s3cret", "turn:nas:3478", new ManualTime(), () => "203.0.113.7");
        Assert.Equal(new[] { "turn:nas:3478" }, turn.IceServers().Single(s => s.Username is not null).Urls);
    }
}
