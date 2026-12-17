using LoLProximityChat.Core.Services;

public class LcuLobbyTests
{
    [Fact]
    public void Lockfile_gives_port_and_password()
        => Assert.Equal((52437, "abc_DEF-123"), LcuLobby.ParseLockfile("LeagueClient:18832:52437:abc_DEF-123:https"));

    // LeagueClientUx.exe's command line (trimmed), League installed outside C:\Riot Games
    private const string ClientCommandLine =
        "\"D:/Games/Riot Games/League of Legends/LeagueClientUx.exe\" \"--riotclient-auth-token=rc-token\" " +
        "\"--riotclient-app-port=61000\" \"--remoting-auth-token=Ab_c-12\" \"--app-port=52437\" " +
        "\"--install-directory=D:\\Games\\Riot Games\\League of Legends\" \"--app-name=LeagueClient\"";

    [Fact]
    public void Client_command_line_gives_port_token_and_install_directory()
        => Assert.Equal(new LeagueClientInfo(52437, "Ab_c-12", @"D:\Games\Riot Games\League of Legends"),
                        LcuLobby.ParseCommandLine(ClientCommandLine));

    [Fact]
    public void Command_line_without_the_client_api_gives_nothing()
        => Assert.Null(LcuLobby.ParseCommandLine("\"LeagueClientUx.exe\" \"--riotclient-app-port=61000\""));

    [Fact]
    public void Malformed_lockfile_gives_nothing()
        => Assert.Null(LcuLobby.ParseLockfile("LeagueClient:18832"));

    // Shape of GET /lol-lobby/v2/lobby (trimmed): members are the humans, bots only appear in gameConfig.customTeam*.
    private const string CustomLobby = """
        {
          "gameConfig": { "isCustom": true, "customTeam100": [], "customTeam200": [] },
          "members": [
            { "puuid": "p-alice", "summonerId": 1, "gameName": "Alice", "tagLine": "EUW", "summonerIconId": 4568, "isBot": false },
            { "puuid": "p-bob", "summonerId": 2, "summonerName": "", "isBot": false }
          ]
        }
        """;

    [Fact]
    public void Custom_lobby_gives_riot_ids_puuids_and_summoner_icons_of_members()
        => Assert.Equal([new LobbyMember("Alice#EUW", "p-alice", 4568), new LobbyMember("", "p-bob", null)],
                        LcuLobby.ParseMembers(CustomLobby));

    [Fact]
    public void Queue_lobby_is_ignored()
        => Assert.Null(LcuLobby.ParseMembers("""{ "gameConfig": { "isCustom": false }, "members": [] }"""));

    [Fact]
    public void Summoner_gives_riot_id()
        => Assert.Equal("Bob#1234", LcuLobby.RiotIdOf("""{ "gameName": "Bob", "tagLine": "1234", "puuid": "p-bob" }"""));

    // GET /lol-summoner/v1/current-summoner names it profileIconId, the lobby summonerIconId
    [Fact]
    public void Current_summoner_gives_its_profile_icon()
        => Assert.Equal(29, LcuLobby.ProfileIconOf("""{ "gameName": "Bob", "tagLine": "1234", "profileIconId": 29 }"""));

    [Fact]
    public void Summoner_without_tag_gives_no_riot_id()
        => Assert.Equal("", LcuLobby.RiotIdOf("""{ "displayName": "Bob" }"""));

    // GET /lol-gameflow/v1/session (trimmed): only a custom game gives a room (#64)
    [Theory]
    [InlineData("""{ "phase": "InProgress", "gameData": { "isCustomGame": true, "queue": { "id": -1 } } }""", true)]
    [InlineData("""{ "phase": "InProgress", "gameData": { "isCustomGame": false, "queue": { "id": 420 } } }""", false)]
    [InlineData("""{ "phase": "InProgress", "gameData": { "queue": { "id": 420 } } }""", false)]
    [InlineData("""{ "phase": "None" }""", false)]
    [InlineData("""{ "gameData": { "isCustomGame": "true" } }""", false)]
    [InlineData("not json", false)]
    public void Only_a_custom_game_session_counts_as_custom(string sessionJson, bool custom)
        => Assert.Equal(custom, LcuLobby.IsCustomGame(sessionJson));
}
