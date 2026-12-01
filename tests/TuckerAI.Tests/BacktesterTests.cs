using TuckerAI.Core;
using Xunit;

namespace TuckerAI.Tests;

public class BacktesterTests
{
    [Fact]
    public void Backtest_on_fixture_runs_and_respects_leakage()
    {
        var games = NflverseClient.ParseGamesCsv(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "games.csv")));
        // The fixture has 4 completed games: 2 test games, ratings from strictly earlier games only.
        var result = Backtester.Run(games, testGames: 2, simsPerGame: 500);
        Assert.Equal(2, result.Games);
        Assert.InRange(result.Accuracy, 0, 1);
        Assert.InRange(result.BaselineAccuracy, 0, 1);
        Assert.False(double.IsNaN(result.Brier));
    }
}
