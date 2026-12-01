using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace TuckerAI.Core;

/// <summary>
/// Local SQLite persistence. Stores settings, prediction history (never rewritten),
/// simulation results, market observations and notification history.
/// Clearing the cache removes cached data and simulations but never prediction history.
/// </summary>
public sealed class Database : IDisposable
{
    private readonly SqliteConnection _conn;

    public Database(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _conn = new SqliteConnection($"Data Source={path}");
        _conn.Open();
        Migrate();
    }

    public static string DefaultPath()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TuckerAI");
        return Path.Combine(dir, "tucker.db");
    }

    private void Migrate()
    {
        Exec(@"CREATE TABLE IF NOT EXISTS schema_version (version INTEGER)");
        Exec(@"CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT)");
        Exec(@"CREATE TABLE IF NOT EXISTS predictions (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                created_utc TEXT, game_id TEXT, matchup TEXT, market TEXT, selection TEXT,
                model_prob REAL, market_price REAL, sim_count INTEGER, seed INTEGER,
                model_version TEXT, data_sources TEXT, assumptions TEXT, reason TEXT,
                parent_id INTEGER, change_reason TEXT, status INTEGER, outcome INTEGER,
                settled_utc TEXT, edge_cents REAL, ev_per_100 REAL, is_hypothetical INTEGER)");
        Exec(@"CREATE INDEX IF NOT EXISTS idx_pred_game ON predictions(game_id)");
        Exec(@"CREATE TABLE IF NOT EXISTS sim_results (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                game_id TEXT, scenario_label TEXT, json TEXT, created_utc TEXT)");
        Exec(@"CREATE TABLE IF NOT EXISTS market_obs (
                ticker TEXT, utc TEXT, yes_mid REAL, volume INTEGER)");
        Exec(@"CREATE TABLE IF NOT EXISTS notifications (
                id INTEGER PRIMARY KEY AUTOINCREMENT, utc TEXT, title TEXT, body TEXT, kind TEXT, priority INTEGER, payload_id TEXT)");

        var v = Scalar("SELECT COALESCE(MAX(version),0) FROM schema_version");
        // Future migrations: bump version, apply conditional DDL here.
        if (v is null || Convert.ToInt64(v) == 0) Exec("INSERT INTO schema_version (version) VALUES (1)");
    }

    private void Exec(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    // Settings
    public string GetSetting(string key, string def = "")
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        var r = cmd.ExecuteScalar();
        return r is string s ? s : def;
    }

    public void SetSetting(string key, string value)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "INSERT INTO settings (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = $v";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    // Predictions
    public long SavePrediction(Prediction p)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO predictions
            (created_utc, game_id, matchup, market, selection, model_prob, market_price, sim_count, seed,
             model_version, data_sources, assumptions, reason, parent_id, change_reason, status, outcome,
             settled_utc, edge_cents, ev_per_100, is_hypothetical)
            VALUES
            ($c, $g, $m, $mk, $s, $mp, $pr, $sc, $se, $mv, $ds, $as, $r, $p, $cr, $st, $o, $su, $e, $ev, $h);
            SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$c", p.CreatedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$g", p.GameId);
        cmd.Parameters.AddWithValue("$m", p.Matchup);
        cmd.Parameters.AddWithValue("$mk", p.Market);
        cmd.Parameters.AddWithValue("$s", p.Selection);
        cmd.Parameters.AddWithValue("$mp", p.ModelProb);
        cmd.Parameters.AddWithValue("$pr", p.MarketPriceCents);
        cmd.Parameters.AddWithValue("$sc", p.SimCount);
        cmd.Parameters.AddWithValue("$se", p.Seed);
        cmd.Parameters.AddWithValue("$mv", p.ModelVersion);
        cmd.Parameters.AddWithValue("$ds", p.DataSources);
        cmd.Parameters.AddWithValue("$as", p.Assumptions);
        cmd.Parameters.AddWithValue("$r", p.Reason);
        cmd.Parameters.AddWithValue("$p", p.ParentId);
        cmd.Parameters.AddWithValue("$cr", p.ChangeReason);
        cmd.Parameters.AddWithValue("$st", (int)p.Status);
        cmd.Parameters.AddWithValue("$o", p.Outcome);
        cmd.Parameters.AddWithValue("$su", p.SettledUtc?.ToString("O") ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$e", p.EdgeCents);
        cmd.Parameters.AddWithValue("$ev", p.EvPer100);
        cmd.Parameters.AddWithValue("$h", p.IsHypothetical ? 1 : 0);
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    public List<Prediction> GetPredictions()
    {
        var list = new List<Prediction>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM predictions ORDER BY created_utc DESC";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var p = new Prediction
            {
                Id = reader.GetInt64(reader.GetOrdinal("id")),
                CreatedUtc = DateTime.Parse(reader.GetString(reader.GetOrdinal("created_utc"))),
                GameId = reader.GetString(reader.GetOrdinal("game_id")),
                Matchup = reader.GetString(reader.GetOrdinal("matchup")),
                Market = reader.GetString(reader.GetOrdinal("market")),
                Selection = reader.GetString(reader.GetOrdinal("selection")),
                ModelProb = reader.GetDouble(reader.GetOrdinal("model_prob")),
                MarketPriceCents = reader.GetDouble(reader.GetOrdinal("market_price")),
                SimCount = reader.GetInt64(reader.GetOrdinal("sim_count")),
                Seed = reader.GetInt64(reader.GetOrdinal("seed")),
                ModelVersion = reader.GetString(reader.GetOrdinal("model_version")),
                DataSources = reader.GetString(reader.GetOrdinal("data_sources")),
                Assumptions = reader.GetString(reader.GetOrdinal("assumptions")),
                Reason = reader.GetString(reader.GetOrdinal("reason")),
                ParentId = reader.GetInt64(reader.GetOrdinal("parent_id")),
                ChangeReason = reader.GetString(reader.GetOrdinal("change_reason")),
                Status = (PredictionStatus)reader.GetInt32(reader.GetOrdinal("status")),
                Outcome = reader.GetInt32(reader.GetOrdinal("outcome")),
                EdgeCents = reader.IsDBNull(reader.GetOrdinal("edge_cents")) ? 0 : reader.GetDouble(reader.GetOrdinal("edge_cents")),
                EvPer100 = reader.IsDBNull(reader.GetOrdinal("ev_per_100")) ? 0 : reader.GetDouble(reader.GetOrdinal("ev_per_100")),
                IsHypothetical = reader.GetInt32(reader.GetOrdinal("is_hypothetical")) == 1
            };
            if (!reader.IsDBNull(reader.GetOrdinal("settled_utc")))
                p.SettledUtc = DateTime.Parse(reader.GetString(reader.GetOrdinal("settled_utc")));
            list.Add(p);
        }
        return list;
    }

    public void SettlePrediction(long id, bool correct)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "UPDATE predictions SET status = 1, outcome = $o, settled_utc = $u WHERE id = $i AND status = 0";
        cmd.Parameters.AddWithValue("$o", correct ? 1 : 2);
        cmd.Parameters.AddWithValue("$u", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$i", id);
        cmd.ExecuteNonQuery();
    }

    // Simulation cache
    public void SaveSimResult(SimResult result)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "INSERT INTO sim_results (game_id, scenario_label, json, created_utc) VALUES ($g, $s, $j, $c)";
        cmd.Parameters.AddWithValue("$g", result.GameId);
        cmd.Parameters.AddWithValue("$s", result.ScenarioLabel);
        cmd.Parameters.AddWithValue("$j", JsonSerializer.Serialize(result));
        cmd.Parameters.AddWithValue("$c", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public SimResult? GetLatestSim(string gameId, string scenarioLabel)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT json FROM sim_results WHERE game_id = $g AND scenario_label = $s ORDER BY id DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$g", gameId);
        cmd.Parameters.AddWithValue("$s", scenarioLabel);
        var json = cmd.ExecuteScalar() as string;
        return json is null ? null : JsonSerializer.Deserialize<SimResult>(json);
    }

    // Market observations (price history)
    public void AddMarketObservation(KalshiMarket m)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "INSERT INTO market_obs (ticker, utc, yes_mid, volume) VALUES ($t, $u, $y, $v)";
        cmd.Parameters.AddWithValue("$t", m.Ticker);
        cmd.Parameters.AddWithValue("$u", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$y", m.MidYes);
        cmd.Parameters.AddWithValue("$v", m.VolumeLong);
        cmd.ExecuteNonQuery();
    }

    // Notifications
    public void AddNotification(NotificationItem n)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "INSERT INTO notifications (utc, title, body, kind, priority, payload_id) VALUES ($u, $t, $b, $k, $p, $pi)";
        cmd.Parameters.AddWithValue("$u", n.Utc.ToString("O"));
        cmd.Parameters.AddWithValue("$t", n.Title);
        cmd.Parameters.AddWithValue("$b", n.Body);
        cmd.Parameters.AddWithValue("$k", n.Kind);
        cmd.Parameters.AddWithValue("$p", n.Priority);
        cmd.Parameters.AddWithValue("$pi", n.PayloadId);
        cmd.ExecuteNonQuery();
    }

    public List<NotificationItem> GetNotifications(int limit = 100)
    {
        var list = new List<NotificationItem>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT utc, title, body, kind, priority, payload_id FROM notifications ORDER BY id DESC LIMIT $l";
        cmd.Parameters.AddWithValue("$l", limit);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new NotificationItem
            {
                Utc = DateTime.Parse(reader.GetString(0)),
                Title = reader.GetString(1),
                Body = reader.GetString(2),
                Kind = reader.GetString(3),
                Priority = reader.GetInt32(4),
                PayloadId = reader.GetString(5)
            });
        }
        return list;
    }

    /// <summary>Clear cached data without touching prediction or notification history.</summary>
    public void ClearCache()
    {
        Exec("DELETE FROM sim_results");
        Exec("DELETE FROM market_obs");
    }

    public void Dispose() => _conn.Dispose();
}
