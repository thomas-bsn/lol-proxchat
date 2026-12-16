namespace LoLProximityChat.Core.Services
{
    public enum AppScreen { FirstLaunch, Waiting, InGame, TestMode, Problem }
    public enum AppProblem { None, DiscordClosed, ServerUnreachable, NotInVoiceChannel, UpdateRequired }

    public record AppStatus(
        bool DiscordLinked,
        bool ConnectionChecked, // false while the first Discord/server connection attempt runs
        bool DiscordRunning,
        bool ServerConnected,
        bool? InVoiceChannel, // null until Discord has told us the selected channel
        bool InGame,
        bool TestMode,
        bool UpdateRequired = false); // the server turned this version away

    public record VoiceMember(string Name, bool HasRiftVoice);

    // Which main-window screen to show. Priority: update required > first launch > problem > in game > test mode > waiting.
    public static class ScreenRules
    {
        public static (AppScreen, AppProblem) Pick(AppStatus s)
        {
            if (s.UpdateRequired) return (AppScreen.Problem, AppProblem.UpdateRequired); // nothing else works until then
            if (!s.DiscordLinked) return (AppScreen.FirstLaunch, AppProblem.None);
            var problem = !s.ConnectionChecked ? AppProblem.None
                        : !s.DiscordRunning ? AppProblem.DiscordClosed
                        : !s.ServerConnected ? AppProblem.ServerUnreachable
                        : s.InVoiceChannel == false ? AppProblem.NotInVoiceChannel
                        : AppProblem.None;
            if (problem != AppProblem.None) return (AppScreen.Problem, problem);
            if (s.InGame) return (AppScreen.InGame, AppProblem.None);
            if (s.TestMode) return (AppScreen.TestMode, AppProblem.None);
            return (AppScreen.Waiting, AppProblem.None);
        }

        // Discord usernames are case-insensitive. Members of our room, or online by the server, have the app.
        public static List<VoiceMember> VoiceRoster(
            IEnumerable<string> voiceMembers, IEnumerable<string> roomDiscordNames, string myDiscordName)
        {
            var withApp = new HashSet<string>(roomDiscordNames, StringComparer.OrdinalIgnoreCase) { myDiscordName };
            return voiceMembers.Select(m => new VoiceMember(m, withApp.Contains(m))).ToList();
        }
    }
}
