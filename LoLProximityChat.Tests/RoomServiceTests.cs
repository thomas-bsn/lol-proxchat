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

    [Fact]
    public void ComputeVolumes_sends_nothing_right_after_join()
    {
        var rooms = new RoomService();
        rooms.AddPlayer("conn1", "Alice", "ROOM", "alice_dc");
        rooms.AddPlayer("conn2", "Bob", "ROOM", "bob_dc");
        Assert.Empty(rooms.ComputeVolumes("ROOM"));
    }

    [Fact]
    public void ComputeVolumes_ignores_player_without_position()
    {
        var rooms = new RoomService();
        rooms.AddPlayer("conn1", "Alice", "ROOM", "alice_dc");
        rooms.AddPlayer("conn2", "Bob", "ROOM", "bob_dc");
        rooms.UpdatePosition("ROOM", "Alice", 1000, 1000);

        var result = rooms.ComputeVolumes("ROOM");

        Assert.False(result.ContainsKey("Bob"));
        Assert.Empty(result["Alice"].volumes);
    }

    [Fact]
    public void ComputeVolumes_includes_players_once_both_positioned()
    {
        var rooms = new RoomService();
        rooms.AddPlayer("conn1", "Alice", "ROOM", "alice_dc");
        rooms.AddPlayer("conn2", "Bob", "ROOM", "bob_dc");
        rooms.UpdatePosition("ROOM", "Alice", 1000, 1000);
        rooms.UpdatePosition("ROOM", "Bob", 1000, 1000);

        var result = rooms.ComputeVolumes("ROOM");

        Assert.Equal(1f, result["Alice"].volumes["Bob"]);
        Assert.Equal(1f, result["Bob"].volumes["Alice"]);
    }
}
