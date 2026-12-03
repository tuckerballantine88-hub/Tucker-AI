using System.Text.Json;

namespace TuckerAI.Core;

/// <summary>
/// ESPN public sports API (site.api.espn.com). Free, public, no key.
/// Used for: scoreboard, schedule by week, event summaries (box score / injuries), teams, rosters.
/// All data shown in the app comes from these live responses - nothing is fabricated.
/// </summary>
public sealed class EspnClient
{
    public const string Base = "https://site.api.espn.com/apis/site/v2/sports/football/nfl";
    private const string WebBase = "https://site.web.api.espn.com/apis/common/v3/sports/football/nfl";

    public int LastWeek;
    public int LastSeasonType;

    public async Task<List<Game>> GetScoreboardAsync(int? week = null, int seasonType = 2, CancellationToken ct = default)
    {
        string url = $"{Base}/scoreboard";
        if (week.HasValue) url += $"?week={week.Value}&seasontype={seasonType}";
        using var doc = await Net.GetJsonAsync(url, ct).ConfigureAwait(false);
        if (Json.Obj(doc.RootElement, "week").TryGetProperty("number", out var wk)) LastWeek = wk.GetInt32();
        LastSeasonType = Json.I(doc.RootElement, "seasontype", seasonType);
        return ParseScoreboard(doc.RootElement);
    }

    public static List<Game> ParseScoreboard(JsonElement root)
    {
        var games = new List<Game>();
        foreach (var ev in Json.Array(root, "events").EnumerateArray())
        {
            var g = new Game { Id = Json.S(ev, "id"), Source = "ESPN public API" };
            if (Json.Obj(ev, "date").ValueKind != JsonValueKind.Object)
            {
                if (ev.TryGetProperty("date", out var dt) && DateTime.TryParse(dt.GetString(), out var when))
                    g.StartTimeUtc = DateTime.SpecifyKind(when, DateTimeKind.Utc);
            }
            foreach (var comp in Json.Array(ev, "competitions").EnumerateArray())
            {
                foreach (var c in Json.Array(comp, "competitors").EnumerateArray())
                {
                    var team = new TeamInfo
                    {
                        Id = Json.S(Json.Obj(c, "team"), "id"),
                        Name = Json.S(Json.Obj(c, "team"), "displayName"),
                        Abbreviation = Json.S(Json.Obj(c, "team"), "abbreviation"),
                        Record = GetRecord(c)
                    };
                    if (Json.Obj(c, "team").TryGetProperty("logo", out var logo) && logo.ValueKind == JsonValueKind.String)
                        team.LogoUrl = logo.GetString() ?? "";
                    if (Json.S(c, "homeAway") == "home")
                    {
                        g.Home = team;
                        g.HomeScore = Json.I(c, "score");
                    }
                    else
                    {
                        g.Away = team;
                        g.AwayScore = Json.I(c, "score");
                    }
                }
                var status = Json.Obj(comp, "status");
                var type = Json.Obj(status, "type");
                var state = Json.S(type, "state"); // pre / in / post
                g.Status = state switch
                {
                    "in" => GameStatus.InProgress,
                    "post" => GameStatus.Final,
                    _ => GameStatus.Scheduled
                };
                if (Json.S(type, "name")?.Contains("Canceled", StringComparison.OrdinalIgnoreCase) == true) g.Status = GameStatus.Canceled;
                if (Json.S(type, "name")?.Contains("Postponed", StringComparison.OrdinalIgnoreCase) == true) g.Status = GameStatus.Postponed;
                g.Quarter = Json.I(type, "period") > 0 ? $"Q{Json.I(type, "period")}" : "";
                g.Clock = Json.S(type, "displayClock");
            }
            if (Json.Obj(ev, "venue").ValueKind == JsonValueKind.Object)
            {
                g.Venue = string.Join(", ", new[] { Json.S(Json.Obj(ev, "venue"), "fullName"), Json.S(Json.Obj(ev, "venue"), "city") }.Where(s => !string.IsNullOrEmpty(s)));
                var weather = Json.Obj(ev, "weather");
                if (weather.ValueKind == JsonValueKind.Object)
                {
                    var display = Json.S(weather, "displayValue");
                    if (!string.IsNullOrEmpty(display)) g.Weather = display;
                }
            }
            games.Add(g);
        }
        return games;
    }

    private static string GetRecord(JsonElement competitor)
    {
        var recs = Json.Array(competitor, "records");
        if (recs.ValueKind != JsonValueKind.Array) return "";
        foreach (var r in recs.EnumerateArray())
        {
            var t = Json.S(r, "type");
            var summary = Json.S(r, "summary");
            if (!string.IsNullOrEmpty(summary) && (t == "total" || string.IsNullOrEmpty(t))) return summary;
        }
        return "";
    }

    /// <summary>Event summary: injuries, box score leaders, drive info where published.</summary>
    public async Task<JsonDocument> GetSummaryAsync(string eventId, CancellationToken ct = default)
        => await Net.GetJsonAsync($"{Base}/summary?event={eventId}", ct).ConfigureAwait(false);

    public static List<InjuryNote> ParseInjuries(JsonElement summaryRoot, string teamAbbr, DateTime seenUtc)
    {
        var list = new List<InjuryNote>();
        foreach (var ti in Json.Array(summaryRoot, "injuries").EnumerateArray())
        {
            var team = Json.S(Json.Obj(ti, "team"), "abbreviation");
            foreach (var inj in Json.Array(ti, "injuries").EnumerateArray())
            {
                var athlete = Json.Obj(inj, "athlete");
                var status = Json.S(inj, "status");
                if (string.IsNullOrEmpty(status)) status = Json.S(Json.Obj(inj, "status"), "type");
                list.Add(new InjuryNote
                {
                    PlayerName = Json.S(athlete, "displayName"),
                    TeamAbbr = string.IsNullOrEmpty(team) ? teamAbbr : team,
                    Position = Json.S(athlete, "position") is { } p ? Json.S(Json.Obj(athlete, "position"), "abbreviation") : "",
                    Status = status,
                    Source = "ESPN (official injury reporting)",
                    SeenUtc = seenUtc,
                    Confirmed = status.Contains("Out", StringComparison.OrdinalIgnoreCase)
                             || status.Contains("Doubtful", StringComparison.OrdinalIgnoreCase)
                             || status.Contains("Questionable", StringComparison.OrdinalIgnoreCase)
                             || status.Contains("IR", StringComparison.OrdinalIgnoreCase)
                });
            }
        }
        return list;
    }

    public async Task<List<TeamInfo>> GetTeamsAsync(CancellationToken ct = default)
    {
        using var doc = await Net.GetJsonAsync($"{Base}/teams", ct).ConfigureAwait(false);
        var teams = new List<TeamInfo>();

        void AddTeam(JsonElement t)
        {
            var team = Json.Obj(t, "team");
            if (team.ValueKind != JsonValueKind.Object) team = t;
            var info = new TeamInfo { Id = Json.S(team, "id"), Name = Json.S(team, "displayName"), Abbreviation = Json.S(team, "abbreviation") };
            if (team.TryGetProperty("logo", out var logo) && logo.ValueKind == JsonValueKind.String) info.LogoUrl = logo.GetString() ?? "";
            if (info.Abbreviation.Length > 0) teams.Add(info);
        }

        // Shape A: groups[] -> teams[]
        foreach (var group in Json.Array(doc.RootElement, "groups").EnumerateArray())
            foreach (var t in Json.Array(group, "teams").EnumerateArray())
                AddTeam(t);

        // Shape B: sports[] -> leagues[] -> teams[]
        if (teams.Count == 0)
            foreach (var sport in Json.Array(doc.RootElement, "sports").EnumerateArray())
                foreach (var league in Json.Array(sport, "leagues").EnumerateArray())
                    foreach (var t in Json.Array(league, "teams").EnumerateArray())
                        AddTeam(t);

        return teams;
    }

    /// <summary>
    /// Team roster. ESPN groups some team pages by unit
    /// ({ "position": "offense", "items": [ {athlete}, ... ] }), so both the
    /// grouped and the flat shape are read - otherwise a whole roster looks like
    /// six empty rows.
    /// </summary>
    public async Task<List<PlayerProfile>> GetRosterAsync(string teamAbbr, CancellationToken ct = default)
    {
        using var doc = await Net.GetJsonAsync($"{Base}/teams/{Uri.EscapeDataString(teamAbbr)}/roster", ct).ConfigureAwait(false);
        var players = new List<PlayerProfile>();
        foreach (var group in Json.Array(doc.RootElement, "athletes").EnumerateArray())
        {
            var items = Json.Array(group, "items");
            if (items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0)
            {
                foreach (var item in items.EnumerateArray()) AddPlayer(item, teamAbbr, players);
            }
            else
            {
                AddPlayer(group, teamAbbr, players);
            }
        }
        return players;
    }

    private static void AddPlayer(JsonElement entry, string teamAbbr, List<PlayerProfile> players)
    {
        var athlete = Json.Obj(entry, "athlete").ValueKind == JsonValueKind.Object ? Json.Obj(entry, "athlete") : entry;
        var name = Json.S(athlete, "displayName");
        if (string.IsNullOrEmpty(name)) name = Json.S(athlete, "fullName");
        if (string.IsNullOrEmpty(name)) return;

        var position = Json.S(Json.Obj(athlete, "position"), "abbreviation");
        if (string.IsNullOrEmpty(position)) position = Json.S(athlete, "position");

        var id = Json.S(athlete, "id");
        var headshot = Json.S(athlete, "headshot");
        if (string.IsNullOrEmpty(headshot)) headshot = Json.S(Json.Obj(athlete, "headshot"), "href");

        players.Add(new PlayerProfile
        {
            Id = string.IsNullOrEmpty(id) ? Json.S(entry, "id") : id,
            Name = name,
            Position = position.ToUpperInvariant(),
            TeamAbbr = teamAbbr.ToUpperInvariant(),
            HeadshotUrl = headshot,
            Number = Json.I(entry, "jersey") is var n && n > 0 ? n : Json.I(athlete, "jersey")
        });
    }

    /// <summary>
    /// Athlete game log (ESPN common v3 endpoint). Returns season game lines used for
    /// usage-based player projections. May be unavailable for some athletes - callers must
    /// treat empty results as "no data", never as zeros.
    /// </summary>
    public async Task<List<PlayerGameLine>> GetAthleteGameLogAsync(string athleteId, CancellationToken ct = default)
    {
        using var doc = await Net.GetJsonAsync($"{WebBase}/athletes/{athleteId}/gamelog", ct).ConfigureAwait(false);
        return ParseGameLog(doc.RootElement);
    }

    public static List<PlayerGameLine> ParseGameLog(JsonElement root)
    {
        var lines = new List<PlayerGameLine>();
        foreach (var ev in Json.Array(root, "events").EnumerateArray())
        {
            var labels = new List<string>();
            foreach (var l in Json.Array(ev, "labels").EnumerateArray()) labels.Add(l.GetString() ?? "");
            var stats = new List<string>();
            foreach (var s in Json.Array(ev, "stats").EnumerateArray()) stats.Add(s.GetString() ?? "");

            if (labels.Count != stats.Count || labels.Count == 0) continue;

            var line = new PlayerGameLine();
            if (DateTime.TryParse(Json.S(ev, "date"), out var d)) line.DateUtc = DateTime.SpecifyKind(d, DateTimeKind.Utc);

            // Opponent (format: "vs ARI" / "@ DAL")
            var opp = Json.S(ev, "opponent");
            if (opp.Length >= 3) line.OppAbbr = opp.Substring(opp.Length - 3).ToUpperInvariant();
            line.Home = !opp.StartsWith("@", StringComparison.Ordinal);

            // Ordered yardage/touchdown labels map to pass/rush/receive in this order.
            var ydsIdx = LabelsOrdered(labels, "YDS");
            var tdIdx = LabelsOrdered(labels, "TD");
            bool hasPass = labels.Contains("CMP/ATT");
            bool hasRush = labels.Contains("CAR");
            bool hasRec = labels.Contains("REC");

            var cats = new List<string>();
            if (hasPass) cats.Add("pass");
            if (hasRush) cats.Add("rush");
            if (hasRec) cats.Add("recv");
            if (cats.Count == 0) cats.Add("recv"); // TE/WR fallback

            for (int i = 0; i < ydsIdx.Count && i < cats.Count; i++)
            {
                int yds = ParseStat(stats, ydsIdx[i]);
                int td = i < tdIdx.Count ? ParseStat(stats, tdIdx[i]) : 0;
                switch (cats[i])
                {
                    case "pass":
                        line.PassYds = yds; line.PassTd = td;
                        var cmpAtt = stats[labels.IndexOf("CMP/ATT")];
                        var parts = cmpAtt.Split('/');
                        line.Ints = ParseStat(labels, stats, "INT");
                        if (parts.Length == 2 && int.TryParse(parts[1], out var att)) line.PassAtt = att;
                        break;
                    case "rush":
                        line.RushYds = yds; line.RushTd = td;
                        line.RushAtt = ParseStat(labels, stats, "CAR");
                        break;
                    case "recv":
                        line.RecYds = yds; line.RecTd = td;
                        line.Rec = ParseStat(labels, stats, "REC");
                        line.Targets = ParseStat(labels, stats, "TGTS");
                        break;
                }
            }
            lines.Add(line);
        }
        return lines;
    }

    private static List<int> LabelsOrdered(List<string> labels, string name)
    {
        var result = new List<int>();
        for (int i = 0; i < labels.Count; i++)
            if (labels[i].Equals(name, StringComparison.OrdinalIgnoreCase) || labels[i].StartsWith(name + ".", StringComparison.OrdinalIgnoreCase))
                result.Add(i);
        return result;
    }

    private static int ParseStat(List<string> labels, List<string> stats, string label)
    {
        var idx = labels.FindIndex(l => l.Equals(label, StringComparison.OrdinalIgnoreCase) || l.StartsWith(label + ".", StringComparison.Ordinal));
        return idx >= 0 && idx < stats.Count && int.TryParse(stats[idx], out var v) ? v : 0;
    }

    private static int ParseStat(List<string> stats, int idx)
        => idx >= 0 && idx < stats.Count && int.TryParse(stats[idx], out var v) ? v : 0;
}
