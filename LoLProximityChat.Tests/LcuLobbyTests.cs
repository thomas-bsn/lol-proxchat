using LoLProximityChat.Core.Services;

public class LcuLobbyTests
{
    [Fact]
    public void Lockfile_gives_port_and_password()
        => Assert.Equal((52437, "abc_DEF-123"), LcuLobby.ParseLockfile("LeagueClient:18832:52437:abc_DEF-123:https"));

    [Fact]
    public void Malformed_lockfile_gives_nothing()
        => Assert.Null(LcuLobby.ParseLockfile("LeagueClient:18832"));

    // Shape of GET /lol-lobby/v2/lobby (trimmed): members are the humans, bots only appear in gameConfig.customTeam*.
    private const string CustomLobby = """
        {
          "gameConfig": { "isCustom": true, "customTeam100": [], "customTeam200": [] },
          "members": [
            { "puuid": "p-alice", "summonerId": 1, "gameName": "Alice", "tagLine": "EUW", "isBot": false },
            { "puuid": "p-bob", "summonerId": 2, "summonerName": "", "isBot": false }
          ]
        }
        """;

    [Fact]
    public void Custom_lobby_gives_riot_ids_and_puuids_of_members()
        => Assert.Equal([new LobbyMember("Alice#EUW", "p-alice"), new LobbyMember("", "p-bob")],
                        LcuLobby.ParseMembers(CustomLobby));

    [Fact]
    public void Queue_lobby_is_ignored()
        => Assert.Null(LcuLobby.ParseMembers("""{ "gameConfig": { "isCustom": false }, "members": [] }"""));

    [Fact]
    public void Summoner_gives_riot_id()
        => Assert.Equal("Bob#1234", LcuLobby.RiotIdOf("""{ "gameName": "Bob", "tagLine": "1234", "puuid": "p-bob" }"""));

    [Fact]
    public void Summoner_without_tag_gives_no_riot_id()
        => Assert.Equal("", LcuLobby.RiotIdOf("""{ "displayName": "Bob" }"""));
}
