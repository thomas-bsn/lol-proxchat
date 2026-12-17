namespace LoLProximityChat.Core.Services
{
    public enum AppScreen { FirstLaunch, Waiting, InGame, TestMode, Problem }
    public enum AppProblem { None, ServerUnreachable, UpdateRequired }

    public record AppStatus(
        bool VoiceChosen, // the first launch screen saved a mic and a mode
        bool ConnectionChecked, // false while the first server connection attempt runs
        bool ServerConnected,
        bool InGame,
        bool TestMode,
        bool UpdateRequired = false); // the server turned this version away

    public record LobbyPlayer(string RiotId, bool HasRiftVoice);

    // Which main-window screen to show. Priority: update required > first launch > problem > in game > test mode > waiting.
    public static class ScreenRules
    {
        public static (AppScreen, AppProblem) Pick(AppStatus s)
        {
            if (s.UpdateRequired) return (AppScreen.Problem, AppProblem.UpdateRequired); // nothing else works until then
            if (!s.VoiceChosen) return (AppScreen.FirstLaunch, AppProblem.None);
            if (s.ConnectionChecked && !s.ServerConnected) return (AppScreen.Problem, AppProblem.ServerUnreachable);
            if (s.InGame) return (AppScreen.InGame, AppProblem.None);
            if (s.TestMode) return (AppScreen.TestMode, AppProblem.None);
            return (AppScreen.Waiting, AppProblem.None);
        }

        // Riot IDs are case-insensitive. Players online by the server (presence) have the app, and so do I.
        public static List<LobbyPlayer> LobbyRoster(IEnumerable<string> members, IEnumerable<string> online, string me)
        {
            var withApp = new HashSet<string>(online, StringComparer.OrdinalIgnoreCase) { me };
            return members.Select(m => new LobbyPlayer(m, withApp.Contains(m))).ToList();
        }
    }
}
