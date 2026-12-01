using System.Globalization;
using System.Text;

namespace TuckerAI.Core;

/// <summary>
/// nflverse public datasets (github.com/nflverse/nfldata). Free and open.
/// games.csv provides historical results (team ratings, backtesting) and full schedules.
/// Updated by the nflverse project on its own schedule - never treated as a live feed.
/// </summary>
public sealed class NflverseClient
{
    public const string GamesCsvUrl = "https://raw.githubusercontent.com/nflverse/nfldata/master/data/games.csv";

    public sealed class HistoricalGame
    {
        public string GameId = "";
        public int Season;
        public int Week;
        public string GameType = "";   // REG / WC / DIV / CON / SB
        public DateTime KickoffUtc;
        public string AwayTeam = "";
        public string HomeTeam = "";
        public int? AwayScore;
        public int? HomeScore;
        public int? Temp;
        public int? Wind;
        public bool Completed => HomeScore.HasValue && AwayScore.HasValue;
        public string Label => $"{AwayTeam} @ {HomeTeam}";
    }

    public async Task<List<HistoricalGame>> GetGamesAsync(CancellationToken ct = default)
    {
        var csv = await Net.GetStringAsync(GamesCsvUrl, ct, timeoutSec: 30).ConfigureAwait(false);
        return ParseGamesCsv(csv);
    }

    public static List<HistoricalGame> ParseGamesCsv(string csv)
    {
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 2) return new List<HistoricalGame>();
        var header = lines[0].Split(',');
        var col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < header.Length; i++) col[header[i].Trim()] = i;

        var result = new List<HistoricalGame>();
        for (int r = 1; r < lines.Length; r++)
        {
            // RFC4180-ish split; nflverse games.csv rarely contains quoted commas, but handle simple quotes.
            var cells = SplitCsvLine(lines[r]);
            if (cells.Length < header.Length) continue;
            string G(string name) => col.TryGetValue(name, out var i) && i < cells.Length ? cells[i] : "";
            string? N(string name) => int.TryParse(G(name), out var v) ? v : null;

            var g = new HistoricalGame
            {
                GameId = G("game_id"),
                Season = N("season") ?? 0,
                Week = N("week") ?? 0,
                GameType = G("game_type"),
                AwayTeam = G("away_team").ToUpperInvariant(),
                HomeTeam = G("home_team").ToUpperInvariant(),
                AwayScore = N("away_score"),
                HomeScore = N("home_score"),
                Temp = N("temp"),
                Wind = N("wind")
            };
            if (DateTime.TryParse(G("gameday"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var day))
            {
                var t = G("gametime");
                if (TimeSpan.TryParse(t, CultureInfo.InvariantCulture, out var ts))
                    g.KickoffUtc = day.Date + ts;
                else g.KickoffUtc = day.Date;
            }
            if (!string.IsNullOrEmpty(g.HomeTeam) && !string.IsNullOrEmpty(g.AwayTeam))
                result.Add(g);
        }
        return result;
    }

    private static string[] SplitCsvLine(string line)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"') quoted = !quoted;
            else if (c == ',' && !quoted) { cells.Add(sb.ToString().Trim()); sb.Clear(); }
            else sb.Append(c);
        }
        cells.Add(sb.ToString().Trim());
        return cells.ToArray();
    }
}

/// <summary>
/// Builds leakage-safe team ratings from chronological history: rolling averages of points
/// scored and allowed through a cutoff date (no future data enters a rating for an earlier game).
/// </summary>
public static class TeamRatingsBuilder
{
    public static Dictionary<string, TeamRating> Build(IEnumerable<NflverseClient.HistoricalGame> games, DateTime cutoffUtc, int window = 8)
    {
        var byTeam = new Dictionary<string, List<(DateTime d, int forPts, int againstPts, bool home)>>();
        var passPlays = new Dictionary<string, List<double>>(); // proxy: pass rate not in games.csv, keep league default
        foreach (var g in games.Where(x => x.Completed && x.KickoffUtc <= cutoffUtc).OrderBy(x => x.KickoffUtc))
        {
            Add(byTeam, g.HomeTeam, g.KickoffUtc, g.HomeScore!.Value, g.AwayScore!.Value, true);
            Add(byTeam, g.AwayTeam, g.KickoffUtc, g.AwayScore!.Value, g.HomeScore!.Value, false);
        }

        var ratings = new Dictionary<string, TeamRating>(StringComparer.OrdinalIgnoreCase);
        foreach (var (abbr, list) in byTeam)
        {
            var recent = list.TakeLast(window).ToList();
            if (recent.Count == 0) continue;
            ratings[abbr] = new TeamRating
            {
                Abbr = abbr,
                OffPts = recent.Average(x => x.forPts),
                DefPts = recent.Average(x => x.againstPts),
                GamesUsed = recent.Count
            };
        }
        return ratings;
    }

    private static void Add(Dictionary<string, List<(DateTime, int, int, bool)>> byTeam, string abbr, DateTime d, int forPts, int against, bool home)
    {
        if (!byTeam.TryGetValue(abbr, out var list)) { list = new(); byTeam[abbr] = list; }
        list.Add((d, forPts, against, home));
    }

    /// <summary>Merge with league defaults for teams without history (expansion teams, missing data).</summary>
    public static Dictionary<string, TeamRating> WithDefaults(Dictionary<string, TeamRating> ratings)
    {
        var result = new Dictionary<string, TeamRating>(ratings, StringComparer.OrdinalIgnoreCase);
        foreach (var abbr in NflTeams.All)
            if (!result.ContainsKey(abbr))
                result[abbr] = new TeamRating { Abbr = abbr, OffPts = 22.5, DefPts = 22.5, GamesUsed = 0 };
        return result;
    }
}

public static class NflTeams
{
    public static readonly string[] All =
    {
        "ARI","ATL","BAL","BUF","CAR","CHI","CIN","CLE","DAL","DEN","DET","GB","HOU","IND","JAX",
        "KC","LV","LAC","LAR","MIA","MIN","NE","NO","NYG","NYJ","PHI","PIT","SF","SEA","TB","TEN","WAS"
    };
}
