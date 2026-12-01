namespace TuckerAI.Core;

/// <summary>
/// Chronological backtesting with leakage protection: for each historical test game,
/// ratings are built ONLY from games completed before that kickoff. Compares the model
/// against the simplest baseline ("always pick the home team"). Results are separated
/// from live predictions - never mixed into one misleading accuracy number.
/// </summary>
public static class Backtester
{
    public sealed record BacktestResult(int Games, int Hits, int BaselineHits, double Brier, double HomeWinRate)
    {
        public double Accuracy => Games == 0 ? double.NaN : (double)Hits / Games;
        public double BaselineAccuracy => Games == 0 ? double.NaN : (double)BaselineHits / Games;
        public (double lo, double hi) AccuracyCi => Distributions.WilsonInterval(Hits, Math.Max(Games, 1));
    }

    public static async Task<BacktestResult> RunAsync(
        NflverseClient nflverse, int testGames = 120, int simsPerGame = 2000,
        Action<string>? progress = null, CancellationToken ct = default)
    {
        var all = await nflverse.GetGamesAsync(ct).ConfigureAwait(false);
        return Run(all, testGames, simsPerGame, progress, ct);
    }

    public static BacktestResult Run(IEnumerable<NflverseClient.HistoricalGame> allGames,
        int testGames = 120, int simsPerGame = 2000, Action<string>? progress = null, CancellationToken ct = default)
    {
        var completed = allGames.Where(g => g.Completed).OrderBy(g => g.KickoffUtc).ToList();
        var test = completed.TakeLast(testGames).ToList();

        var engine = new MonteCarloEngine();
        int hits = 0, baselineHits = 0;
        var brier = new List<(double, bool)>();

        for (int i = 0; i < test.Count; i++)
        {
            if (ct.IsCancellationRequested) break;
            var g = test[i];

            // Leakage protection: ratings from strictly earlier games only.
            var ratings = TeamRatingsBuilder.Build(completed, g.KickoffUtc);
            ratings = TeamRatingsBuilder.WithDefaults(ratings);

            var game = new Game { Id = g.GameId };
            game.Home.Abbreviation = g.HomeTeam;
            game.Away.Abbreviation = g.AwayTeam;

            var sim = engine.Run(new SimulationInput
            {
                Game = game,
                Ratings = ratings,
                Seed = 424242 + i,
                Count = simsPerGame
            }, null, ct);

            bool homeWon = g.HomeScore!.Value > g.AwayScore!.Value;
            if ((sim.HomeWinProb > 0.5) == homeWon) hits++;
            if (homeWon) baselineHits++;
            brier.Add((sim.HomeWinProb, homeWon));

            progress?.Invoke($"Backtest: {i + 1}/{test.Count} games");
        }

        return new BacktestResult(
            Games: brier.Count,
            Hits: hits,
            BaselineHits: baselineHits,
            Brier: Distributions.BrierScore(brier),
            HomeWinRate: test.Count == 0 ? double.NaN : (double)baselineHits / test.Count);
    }
}
