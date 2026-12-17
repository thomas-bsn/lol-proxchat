using LoLProximityChat.Core.Services;

public class ScreenRulesTests
{
    // Healthy, mic and mode chosen, waiting for a game.
    private static readonly AppStatus Ok = new(
        VoiceChosen: true, ConnectionChecked: true, ServerConnected: true, InGame: false, TestMode: false);

    [Fact]
    public void Mic_and_mode_not_chosen_yet_shows_first_launch()
        => Assert.Equal((AppScreen.FirstLaunch, AppProblem.None), ScreenRules.Pick(Ok with { VoiceChosen = false }));

    [Fact]
    public void Healthy_without_game_shows_waiting()
        => Assert.Equal((AppScreen.Waiting, AppProblem.None), ScreenRules.Pick(Ok));

    [Fact]
    public void In_game_shows_in_game()
        => Assert.Equal((AppScreen.InGame, AppProblem.None), ScreenRules.Pick(Ok with { InGame = true }));

    [Fact]
    public void Test_mode_shows_test_mode()
        => Assert.Equal((AppScreen.TestMode, AppProblem.None), ScreenRules.Pick(Ok with { TestMode = true }));

    [Fact]
    public void Unreachable_server_is_a_problem()
        => Assert.Equal((AppScreen.Problem, AppProblem.ServerUnreachable), ScreenRules.Pick(Ok with { ServerConnected = false }));

    [Fact]
    public void Problems_override_game_and_test_mode()
    {
        Assert.Equal((AppScreen.Problem, AppProblem.ServerUnreachable), ScreenRules.Pick(Ok with { ServerConnected = false, InGame = true }));
        Assert.Equal((AppScreen.Problem, AppProblem.ServerUnreachable), ScreenRules.Pick(Ok with { ServerConnected = false, TestMode = true }));
    }

    [Fact]
    public void No_problem_before_the_first_connection_attempt_ends()
        => Assert.Equal((AppScreen.Waiting, AppProblem.None),
            ScreenRules.Pick(Ok with { ConnectionChecked = false, ServerConnected = false }));

    [Fact]
    public void An_old_version_turned_away_by_the_server_asks_for_an_update_before_anything()
        => Assert.Equal((AppScreen.Problem, AppProblem.UpdateRequired),
            ScreenRules.Pick(Ok with { UpdateRequired = true, VoiceChosen = false, ServerConnected = false }));

    // Waiting screen: the custom lobby's players, those online by the server (any case) and me have Rift Voice.
    [Fact]
    public void Lobby_players_online_or_me_have_rift_voice()
        => Assert.Equal(
            [new LobbyPlayer("Me#EUW", true), new LobbyPlayer("Bob#EUW", true), new LobbyPlayer("Carol#EUW", false)],
            ScreenRules.LobbyRoster(["Me#EUW", "Bob#EUW", "Carol#EUW"], online: ["bob#euw"], me: "Me#EUW"));
}
