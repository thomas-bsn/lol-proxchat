namespace LoLProximityChat.Core.Services
{
    // Who sends the WebRTC offer between two players of a room (#43). No Windows dependency: tested on Linux.
    public static class VoicePeers
    {
        // Riot ID order: only the smaller one, compared ordinally so every machine agrees whatever its culture, ever
        // offers, so two offers can't cross. On a reconnection the client tears down its old peer for that name on
        // PlayerJoined, then this rule applies again.
        public static bool ShouldOffer(string me, string peer) => string.CompareOrdinal(me, peer) < 0;
    }
}
