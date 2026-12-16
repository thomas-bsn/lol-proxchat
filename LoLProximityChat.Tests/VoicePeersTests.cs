using LoLProximityChat.Core.Services;

namespace LoLProximityChat.Tests;

public class VoicePeersTests
{
    [Fact]
    public void Members_offer_to_a_newcomer_and_the_newcomer_waits()
    {
        Assert.True(VoicePeers.ShouldOffer(peerJustJoined: true));   // PlayerJoined
        Assert.False(VoicePeers.ShouldOffer(peerJustJoined: false)); // ExistingPlayers
    }

    [Theory]
    [InlineData("Alice#EUW", "Bob#EUW", true)]
    [InlineData("Bob#EUW", "Alice#EUW", false)]
    [InlineData("Zed#EUW", "alice#EUW", true)]  // ordinal: uppercase sorts before lowercase, whatever the culture
    [InlineData("Ahri#EUW", "Ahri#EUW1", true)]
    public void When_both_offered_the_smaller_Riot_ID_keeps_its_offer(string me, string peer, bool keeps)
    {
        Assert.Equal(keeps, VoicePeers.KeepsOwnOffer(me, peer));
        Assert.Equal(!keeps, VoicePeers.KeepsOwnOffer(peer, me)); // exactly one side keeps it
    }
}
