using LoLProximityChat.Core.Models;
using LoLProximityChat.Core.Services;

public class GameRoomTests
{
    private static List<PlayerInfo> Players(params string[] names)
        => names.Select(n => new PlayerInfo { RiotId = n }).ToList();

    [Fact]
    public void Solo_player_with_known_name_gets_a_room()
        => Assert.Equal("39F474C8", GameRoom.TryGetGameId(Players("Alice#EUW"), "Alice#EUW"));

    [Fact]
    public void Room_id_is_independent_of_player_order()
    {
        Assert.Equal("8FB39150", GameRoom.TryGetGameId(Players("Bob#EUW", "Alice#EUW"), "Alice#EUW"));
        Assert.Equal("8FB39150", GameRoom.TryGetGameId(Players("Alice#EUW", "Bob#EUW"), "Bob#EUW"));
    }

    [Fact]
    public void No_room_without_players()
        => Assert.Null(GameRoom.TryGetGameId(Players(), "Alice"));

    [Fact]
    public void No_room_while_local_name_unknown()
        => Assert.Null(GameRoom.TryGetGameId(Players("Alice"), ""));

    // Lobby (LCU) and game (Live Client API) must give the same room, so nobody changes room at launch.
    [Fact]
    public void Lobby_and_game_give_the_same_room_despite_case_and_spaces()
        => Assert.Equal("8FB39150", GameRoom.FromLobby(["  alice#euw", "BOB#EUW"]));

    [Fact]
    public void Bots_are_not_part_of_the_room_id()
    {
        var players = Players("Alice#EUW", "Bob#EUW");
        players.Add(new PlayerInfo { SummonerName = "Annie Bot", IsBot = true });
        Assert.Equal("8FB39150", GameRoom.TryGetGameId(players, "Alice#EUW"));
    }

    [Fact]
    public void Old_clients_without_riot_id_fall_back_to_summoner_name()
        => Assert.Equal("39F474C8", GameRoom.TryGetGameId([new PlayerInfo { SummonerName = "Alice#EUW" }], "Alice#EUW"));

    [Fact]
    public void Empty_lobby_has_no_room()
        => Assert.Null(GameRoom.FromLobby([]));
    [Fact]
    public void Live_api_joins_a_new_room_only_in_a_custom_game()
    {
        Assert.True(GameRoom.RefusedNotCustom("NEW", "", isCustomGame: false)); // ranked, normal, or client unreachable
        Assert.False(GameRoom.RefusedNotCustom("NEW", "", isCustomGame: true));
        Assert.False(GameRoom.RefusedNotCustom("ROOM", "ROOM", isCustomGame: false)); // joined on the loading screen already
        Assert.False(GameRoom.RefusedNotCustom(null, "", isCustomGame: false)); // nothing to join
    }
}
