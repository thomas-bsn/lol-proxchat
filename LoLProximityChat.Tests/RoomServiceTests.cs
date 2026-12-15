using LoLProximityChat.Server.Services;

namespace LoLProximityChat.Tests;

public class RoomServiceTests
{
    [Fact]
    public void AddPlayer_lists_player_in_room()
    {
        var rooms = new RoomService();
        rooms.AddPlayer("conn1", "Alice", "ROOM", "alice_dc");
        Assert.Equal(["Alice"], rooms.GetPlayerNames("ROOM"));
    }
}
