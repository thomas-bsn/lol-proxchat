using LoLProximityChat.Server.Services;

namespace LoLProximityChat.Tests;

public class HistoryStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("riftvoice-history").FullName;
    private readonly ManualTime _time = new();

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); // releases the file so it can be deleted
        Directory.Delete(_dir, true);
    }

    private HistoryStore Store() => new(Path.Combine(_dir, "riftvoice.db"), _time);

    private ClosedRoom Game(string code, string champion = "Zed", string riot = "Alice#EUW", string reason = "left") =>
        new(code, _time.Now - TimeSpan.FromMinutes(30), _time.Now, reason,
            [new PlayerView(riot, "alice", champion, 0, "ORDER", false, true, _time.Now), new PlayerView("Bob#EUW", "", "Ahri", 0, "CHAOS", true, true, _time.Now)]);

    [Fact]
    public void Records_a_closed_game_with_its_players()
    {
        Store().Add(Game("54F81B7B", reason: "lost"));

        var (total, games) = Store().Query(null, 1, 10); // a new store on the same file: it survives a restart
        var game = Assert.Single(games);
        Assert.Equal(1, total);
        Assert.Equal(("54F81B7B", "lost", TimeSpan.FromMinutes(30)), (game.Code, game.Reason, game.Ended - game.Started));
        Assert.Equal([new HistoryPlayer("Alice#EUW", "alice", "Zed", "ORDER"), new HistoryPlayer("Bob#EUW", "", "Ahri", "CHAOS")], game.Players);
    }

    [Fact]
    public void Ignores_the_test_room()
    {
        var store = Store();
        store.Add(Game(RoomService.TestRoom));
        Assert.Equal(0, store.Query(null, 1, 10).total);
    }

    [Fact]
    public void Forgets_games_older_than_30_days()
    {
        var store = Store();
        store.Add(Game("OLD"));
        _time.Advance(TimeSpan.FromDays(29));
        store.Add(Game("RECENT"));
        _time.Advance(TimeSpan.FromDays(2));
        store.Purge();
        Assert.Equal(["RECENT"], store.Query(null, 1, 10).games.Select(g => g.Code));
    }

    [Fact]
    public void Searches_riot_id_discord_and_champion_newest_first_by_page()
    {
        var store = Store();
        store.Add(Game("G1", champion: "Zed"));
        _time.Advance(TimeSpan.FromHours(1));
        store.Add(Game("G2", champion: "Lux", riot: "Carol#FR1"));
        _time.Advance(TimeSpan.FromHours(1));
        store.Add(Game("G3", champion: "Zed"));

        Assert.Equal(["G3", "G1"], store.Query("zed", 1, 10).games.Select(g => g.Code));
        Assert.Equal(["G2"], store.Query("carol", 1, 10).games.Select(g => g.Code));
        Assert.Equal(3, store.Query("ALICE", 1, 10).total); // the Discord name "alice" is in every game
        Assert.Empty(store.Query("%", 1, 10).games); // a LIKE wildcard is searched as text
        var page2 = store.Query(null, 2, 2);
        Assert.Equal(3, page2.total);
        Assert.Equal(["G1"], page2.games.Select(g => g.Code));
    }

    [Fact]
    public void A_game_cut_by_a_restart_and_resumed_stays_one_game()
    {
        var store = Store();
        var start = _time.Now;
        store.Add(new ClosedRoom("54F81B7B", start, start + TimeSpan.FromMinutes(12), "restart",
            [new PlayerView("Alice#EUW", "alice", "", 0, "", false, true, start)]));
        var back = start + TimeSpan.FromMinutes(12.5);
        store.Add(new ClosedRoom("54F81B7B", back, back + TimeSpan.FromMinutes(20), "left",
            [new PlayerView("Alice#EUW", "alice", "Zed", 0, "ORDER", false, true, back), new PlayerView("Bob#EUW", "", "Ahri", 0, "CHAOS", false, true, back)]));

        var game = Assert.Single(store.Query(null, 1, 10).games);
        Assert.Equal((start, back + TimeSpan.FromMinutes(20), "left"), (game.Started, game.Ended, game.Reason));
        Assert.Equal([new HistoryPlayer("Alice#EUW", "alice", "Zed", "ORDER"), new HistoryPlayer("Bob#EUW", "", "Ahri", "CHAOS")], game.Players);
    }

    [Fact]
    public void A_rematch_of_the_same_lobby_is_a_new_game()
    {
        var store = Store();
        store.Add(Game("54F81B7B")); // ended normally ("left")
        _time.Advance(TimeSpan.FromSeconds(10));
        store.Add(Game("54F81B7B"));
        Assert.Equal(2, store.Query(null, 1, 10).total);
    }

    [Fact]
    public void Stats_count_today_the_week_the_average_length_and_players()
    {
        var store = Store();
        store.Add(Game("WEEK"));
        _time.Advance(TimeSpan.FromDays(3));
        store.Add(Game("TODAY"));
        Assert.Equal(new HistoryStats(1, 2, 30, 2), store.Stats());
    }
}
