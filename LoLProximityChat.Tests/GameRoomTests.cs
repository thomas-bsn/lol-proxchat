using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;

public class GameRoomTests
{
    private static List<PlayerInfo> Players(params string[] names)
        => names.Select(n => new PlayerInfo { SummonerName = n }).ToList();

    [Fact]
    public void Solo_player_with_known_name_gets_a_room()
        => Assert.Equal("3BC51062", GameRoom.TryGetGameId(Players("Alice"), "Alice"));

    [Fact]
    public void Room_id_is_independent_of_player_order()
    {
        Assert.Equal("FE3D1E33", GameRoom.TryGetGameId(Players("Bob", "Alice"), "Alice"));
        Assert.Equal("FE3D1E33", GameRoom.TryGetGameId(Players("Alice", "Bob"), "Bob"));
    }

    [Fact]
    public void No_room_without_players()
        => Assert.Null(GameRoom.TryGetGameId(Players(), "Alice"));

    [Fact]
    public void No_room_while_local_name_unknown()
        => Assert.Null(GameRoom.TryGetGameId(Players("Alice"), ""));
}
