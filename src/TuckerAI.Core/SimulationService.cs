namespace TuckerAI.Core;

/// <summary>
/// Builds simulation inputs from live data: team ratings plus usage-based player models
/// from ESPN rosters and game logs. Rosters are cached (12h). When player data is
/// unavailable the input simply omits that player - the UI reports limited data honestly.
/// </summary>
public static class SimulationService
{
    public sealed record RosterData(List<PlayerProfile> Players, List<PlayerModelInput> ModelInputs, DateTime FetchedUtc);

    public static async Task<SimulationInput> BuildInputAsync(
        EspnClient espn, Game game, Dictionary<string, TeamRating> ratings,
        int count, long seed, Dictionary<string, RosterData>? rosterCache = null,
        CancellationToken ct = default)
    {
        var home = await LoadTeamAsync(espn, game.Home.Abbreviation, rosterCache, ct).ConfigureAwait(false);
        var away = await LoadTeamAsync(espn, game.Away.Abbreviation, rosterCache, ct).ConfigureAwait(false);

        var wind = ExtractWind(game.Weather);
        var precip = ContainsAny(game.Weather, "rain", "showers", "snow", "drizzle", "storm");

        return new SimulationInput
        {
            Game = game,
            Ratings = ratings,
            HomePlayers = home.ModelInputs,
            AwayPlayers = away.ModelInputs,
            WindMph = wind,
            Precipitation = precip,
            Seed = seed,
            Count = count
        };
    }

    public static async Task<RosterData> LoadTeamAsync(EspnClient espn, string teamAbbr, Dictionary<string, RosterData>? cache, CancellationToken ct)
    {
        if (cache is not null && cache.TryGetValue(teamAbbr, out var cached) &&
            (DateTime.UtcNow - cached.FetchedUtc).TotalHours < 12)
            return cached;

        var players = new List<PlayerProfile>();
        var modelInputs = new List<PlayerModelInput>();
        try
        {
            players = await espn.GetRosterAsync(teamAbbr, ct).ConfigureAwait(false);

            // Load usage for the highest-impact offensive players only (keeps request count sane).
            var interesting = players
                .Where(p => p.Position is "QB" or "RB" or "WR" or "TE")
                .GroupBy(p => p.Position).Select(g => g.Take(g.Key == "WR" ? 3 : 2)).SelectMany(g => g)
                .Take(8).ToList();

            foreach (var p in interesting)
            {
                try
                {
                    var lines = await espn.GetAthleteGameLogAsync(p.Id, ct).ConfigureAwait(false);
                    var input = UsageEstimator.FromGameLines(p, lines);
                    if (input is not null) modelInputs.Add(input);
                }
                catch (Exception) { /* gamelog unavailable for this athlete: skip, report limited data */ }
            }
        }
        catch (Exception) { /* roster unavailable: empty input; UI must show data-source status */ }

        var data = new RosterData(players, modelInputs, DateTime.UtcNow);
        if (cache is not null) cache[teamAbbr] = data;
        return data;
    }

    private static bool ContainsAny(string? text, params string[] keys)
        => !string.IsNullOrEmpty(text) && keys.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>Parses wind speed from weather text like "Partly cloudy, 15 MPH winds".</summary>
    public static int ExtractWind(string? weather)
    {
        if (string.IsNullOrEmpty(weather)) return 0;
        var idx = weather.IndexOf("mph", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return 0;
        int start = idx - 1;
        while (start >= 0 && (char.IsDigit(weather[start]) || weather[start] == ' ')) start--;
        var chunk = weather.Substring(start + 1, idx - start - 1).Trim();
        return int.TryParse(chunk, out var v) ? Math.Abs(v) : 0;
    }
}
