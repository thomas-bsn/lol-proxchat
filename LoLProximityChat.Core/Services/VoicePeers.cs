namespace LoLProximityChat.Core.Services
{
    // Who sends the WebRTC offer between two players of a room (#43). No Windows dependency: tested on Linux.
    public static class VoicePeers
    {
        // The members already in the room offer to a newcomer (they get PlayerJoined); the newcomer waits (it gets
        // ExistingPlayers). A reconnection is a new join, so the others offer again.
        public static bool ShouldOffer(bool peerJustJoined) => peerJustJoined;

        // Both offered anyway (two joins crossed on the server): the smaller Riot ID, compared ordinally so every
        // machine agrees whatever its culture, keeps its offer; the other drops its own and answers.
        public static bool KeepsOwnOffer(string me, string peer) => string.CompareOrdinal(me, peer) < 0;
    }
}
