using LoLProximityChat.Core.Services;

public class ScreenRulesTests
{
    // Healthy, linked, waiting for a game.
    private static readonly AppStatus Ok = new(
        DiscordLinked: true, ConnectionChecked: true, DiscordRunning: true,
        ServerConnected: true, InVoiceChannel: true, InGame: false, TestMode: false);

    [Fact]
    public void Unlinked_discord_shows_first_launch()
        => Assert.Equal((AppScreen.FirstLaunch, AppProblem.None), ScreenRules.Pick(Ok with { DiscordLinked = false }));

    [Fact]
    public void Linked_and_healthy_without_game_shows_waiting()
        => Assert.Equal((AppScreen.Waiting, AppProblem.None), ScreenRules.Pick(Ok));

    [Fact]
    public void In_game_shows_in_game()
        => Assert.Equal((AppScreen.InGame, AppProblem.None), ScreenRules.Pick(Ok with { InGame = true }));

    [Fact]
    public void Test_mode_shows_test_mode()
        => Assert.Equal((AppScreen.TestMode, AppProblem.None), ScreenRules.Pick(Ok with { TestMode = true }));

    [Fact]
    public void Discord_closed_shows_its_problem_first()
        => Assert.Equal((AppScreen.Problem, AppProblem.DiscordClosed),
            ScreenRules.Pick(Ok with { DiscordRunning = false, ServerConnected = false, InVoiceChannel = false }));

    [Fact]
    public void Unreachable_server_comes_before_voice_channel()
        => Assert.Equal((AppScreen.Problem, AppProblem.ServerUnreachable),
            ScreenRules.Pick(Ok with { ServerConnected = false, InVoiceChannel = false }));

    [Fact]
    public void Not_in_voice_channel_is_a_problem()
        => Assert.Equal((AppScreen.Problem, AppProblem.NotInVoiceChannel), ScreenRules.Pick(Ok with { InVoiceChannel = false }));

    [Fact]
    public void Problems_override_game_and_test_mode()
    {
        Assert.Equal((AppScreen.Problem, AppProblem.ServerUnreachable), ScreenRules.Pick(Ok with { ServerConnected = false, InGame = true }));
        Assert.Equal((AppScreen.Problem, AppProblem.DiscordClosed), ScreenRules.Pick(Ok with { DiscordRunning = false, TestMode = true }));
    }

    [Fact]
    public void No_problem_before_the_first_connection_attempt_ends()
        => Assert.Equal((AppScreen.Waiting, AppProblem.None),
            ScreenRules.Pick(Ok with { ConnectionChecked = false, DiscordRunning = false, ServerConnected = false }));

    [Fact]
    public void An_old_version_turned_away_by_the_server_asks_for_an_update_before_anything()
        => Assert.Equal((AppScreen.Problem, AppProblem.UpdateRequired),
            ScreenRules.Pick(Ok with { UpdateRequired = true, DiscordLinked = false, ServerConnected = false }));

    [Fact]
    public void Unknown_voice_channel_is_not_a_problem()
        => Assert.Equal((AppScreen.Waiting, AppProblem.None), ScreenRules.Pick(Ok with { InVoiceChannel = null }));

    // Waiting screen: who in the voice channel is in our room (lobby or game), i.e. has the app.
    [Fact]
    public void Voice_members_in_the_room_or_me_have_rift_voice()
        => Assert.Equal(
            [new VoiceMember("me", true), new VoiceMember("Bob", true), new VoiceMember("carol", false)],
            ScreenRules.VoiceRoster(["me", "Bob", "carol"], roomDiscordNames: ["bob"], myDiscordName: "me"));
}
