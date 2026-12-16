using LoLProximityChat.Core.Services;

namespace LoLProximityChat.Tests;

public class VoicePeersTests
{
    [Theory]
    [InlineData("Alice#EUW", "Bob#EUW", true)]
    [InlineData("Bob#EUW", "Alice#EUW", false)]
    [InlineData("Zed#EUW", "alice#EUW", true)]  // ordinal: uppercase sorts before lowercase, whatever the culture
    [InlineData("Ahri#EUW", "Ahri#EUW1", true)]
    public void Only_the_smaller_Riot_ID_offers(string me, string peer, bool offers)
    {
        Assert.Equal(offers, VoicePeers.ShouldOffer(me, peer));
        Assert.Equal(!offers, VoicePeers.ShouldOffer(peer, me)); // exactly one side offers
    }
}
