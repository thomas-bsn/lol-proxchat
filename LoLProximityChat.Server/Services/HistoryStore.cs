using Microsoft.Data.Sqlite;

namespace LoLProximityChat.Server.Services
{
    public record HistoryPlayer(string Riot, string Discord, string Champion, string Team);
    public record HistoryGame(long Id, string Code, DateTimeOffset Started, DateTimeOffset Ended, string Reason, List<HistoryPlayer> Players);
    public record HistoryStats(int Today, int Week, double AverageMinutes, int PlayersSeen);

    // The last games, in SQLite (a file on the /data volume). Only a summary: no position, no log.
    public class HistoryStore
    {
        public static readonly TimeSpan Kept = TimeSpan.FromDays(30);
        // A room cut by a redeploy or a dropped connection, that opens again this soon, is the same game going on
        public static readonly TimeSpan Resumed = TimeSpan.FromSeconds(45);
        private readonly string _connectionString;
        private readonly TimeProvider _time;

        public HistoryStore(string path, TimeProvider? time = null)
        {
            _time = time ?? TimeProvider.System;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            _connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
            Execute("""
                CREATE TABLE IF NOT EXISTS games (id INTEGER PRIMARY KEY, code TEXT NOT NULL, started INTEGER NOT NULL, ended INTEGER NOT NULL, reason TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS games_ended ON games (ended);
                CREATE TABLE IF NOT EXISTS players (game_id INTEGER NOT NULL REFERENCES games (id) ON DELETE CASCADE, riot TEXT NOT NULL, discord TEXT NOT NULL, champion TEXT NOT NULL, team TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS players_game ON players (game_id);
                """);
            Purge();
        }

        private SqliteConnection Open()
        {
            var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var fk = connection.CreateCommand();
            fk.CommandText = "PRAGMA foreign_keys = ON";
            fk.ExecuteNonQuery();
            return connection;
        }

        private void Execute(string sql, params (string name, object value)[] args)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in args) command.Parameters.AddWithValue(name, value);
            command.ExecuteNonQuery();
        }

        // The test mode's room is not a game
        public void Add(ClosedRoom room)
        {
            if (room.Code == RoomService.TestRoom || room.Players.Count == 0) return;
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using var previous = connection.CreateCommand();
            previous.CommandText = "SELECT id FROM games WHERE code = $code AND reason <> 'left' AND ended >= $since ORDER BY ended DESC LIMIT 1";
            previous.Parameters.AddWithValue("$code", room.Code);
            previous.Parameters.AddWithValue("$since", (room.Started - Resumed).ToUnixTimeMilliseconds());
            var resumed = previous.ExecuteScalar() as long?;

            using var game = connection.CreateCommand();
            game.CommandText = resumed is null
                ? "INSERT INTO games (code, started, ended, reason) VALUES ($code, $started, $ended, $reason) RETURNING id"
                : "UPDATE games SET ended = $ended, reason = $reason WHERE id = $id RETURNING id";
            game.Parameters.AddWithValue("$id", resumed ?? 0);
            game.Parameters.AddWithValue("$code", room.Code);
            game.Parameters.AddWithValue("$started", room.Started.ToUnixTimeMilliseconds());
            game.Parameters.AddWithValue("$ended", room.Ended.ToUnixTimeMilliseconds());
            game.Parameters.AddWithValue("$reason", room.Reason);
            var id = (long)game.ExecuteScalar()!;
            foreach (var p in room.Players)
            {
                if (resumed != null) // a player back after the cut is already there: refresh what may have arrived since
                {
                    using var update = connection.CreateCommand();
                    update.CommandText = "UPDATE players SET discord = $discord, champion = CASE WHEN $champion = '' THEN champion ELSE $champion END, team = CASE WHEN $team = '' THEN team ELSE $team END WHERE game_id = $id AND riot = $riot";
                    update.Parameters.AddWithValue("$id", id);
                    update.Parameters.AddWithValue("$riot", p.Riot);
                    update.Parameters.AddWithValue("$discord", p.Discord);
                    update.Parameters.AddWithValue("$champion", p.Champion);
                    update.Parameters.AddWithValue("$team", p.Team);
                    if (update.ExecuteNonQuery() > 0) continue;
                }
                using var player = connection.CreateCommand();
                player.CommandText = "INSERT INTO players (game_id, riot, discord, champion, team) VALUES ($id, $riot, $discord, $champion, $team)";
                player.Parameters.AddWithValue("$id", id);
                player.Parameters.AddWithValue("$riot", p.Riot);
                player.Parameters.AddWithValue("$discord", p.Discord);
                player.Parameters.AddWithValue("$champion", p.Champion);
                player.Parameters.AddWithValue("$team", p.Team);
                player.ExecuteNonQuery();
            }
            transaction.Commit();
            Purge();
        }

        public void Purge() =>
            Execute("DELETE FROM games WHERE ended < $limit", ("$limit", (_time.GetUtcNow() - Kept).ToUnixTimeMilliseconds()));

        // Newest first; q matches a Riot ID, a Discord name or a champion
        public (int total, List<HistoryGame> games) Query(string? q, int page, int size)
        {
            using var connection = Open();
            var filter = string.IsNullOrWhiteSpace(q) ? "" :
                "WHERE EXISTS (SELECT 1 FROM players p WHERE p.game_id = g.id AND (lower(p.riot) LIKE $q ESCAPE '\\' OR lower(p.discord) LIKE $q ESCAPE '\\' OR lower(p.champion) LIKE $q ESCAPE '\\'))";
            var like = "%" + (q ?? "").Trim().ToLowerInvariant().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

            using var count = connection.CreateCommand();
            count.CommandText = $"SELECT count(*) FROM games g {filter}";
            count.Parameters.AddWithValue("$q", like);
            var total = Convert.ToInt32(count.ExecuteScalar());

            var games = new List<HistoryGame>();
            using (var list = connection.CreateCommand())
            {
                list.CommandText = $"SELECT id, code, started, ended, reason FROM games g {filter} ORDER BY started DESC, id DESC LIMIT $size OFFSET $offset";
                list.Parameters.AddWithValue("$q", like);
                list.Parameters.AddWithValue("$size", size);
                list.Parameters.AddWithValue("$offset", (page - 1) * size);
                using var reader = list.ExecuteReader();
                while (reader.Read())
                    games.Add(new HistoryGame(reader.GetInt64(0), reader.GetString(1),
                        DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2)), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3)),
                        reader.GetString(4), new()));
            }
            foreach (var game in games)
            {
                using var players = connection.CreateCommand();
                players.CommandText = "SELECT riot, discord, champion, team FROM players WHERE game_id = $id ORDER BY rowid";
                players.Parameters.AddWithValue("$id", game.Id);
                using var reader = players.ExecuteReader();
                while (reader.Read())
                    game.Players.Add(new HistoryPlayer(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
            }
            return (total, games);
        }

        public HistoryStats Stats()
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            var now = _time.GetUtcNow();
            command.CommandText = """
                SELECT (SELECT count(*) FROM games WHERE ended >= $today),
                       (SELECT count(*) FROM games WHERE ended >= $week),
                       (SELECT coalesce(avg(ended - started), 0) FROM games),
                       (SELECT count(DISTINCT lower(riot)) FROM players)
                """;
            command.Parameters.AddWithValue("$today", new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero).ToUnixTimeMilliseconds());
            command.Parameters.AddWithValue("$week", (now - TimeSpan.FromDays(7)).ToUnixTimeMilliseconds());
            using var reader = command.ExecuteReader();
            reader.Read();
            return new HistoryStats(reader.GetInt32(0), reader.GetInt32(1), Math.Round(reader.GetDouble(2) / 60000, 1), reader.GetInt32(3));
        }
    }
}
