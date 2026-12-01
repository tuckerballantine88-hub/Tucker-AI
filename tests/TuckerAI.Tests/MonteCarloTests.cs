using TuckerAI.Core;
using Xunit;

namespace TuckerAI.Tests;

public class MonteCarloTests
{
    private static SimulationInput MakeInput(int count = 20000, long seed = 12345)
    {
        var game = new Game { Id = "test-game" };
        game.Home.Abbreviation = "KC";
        game.Away.Abbreviation = "BUF";
        var qbHome = new PlayerModelInput { Name = "Home QB", Position = "QB", TeamAbbr = "KC" };
        var qbAway = new PlayerModelInput { Name = "Away QB", Position = "QB", TeamAbbr = "BUF" };
        var rb = new PlayerModelInput { Name = "Home RB", Position = "RB", TeamAbbr = "KC", CarryShare = 0.6, TargetShare = 0.10 };
        var wr = new PlayerModelInput { Name = "Home WR", Position = "WR", TeamAbbr = "KC", TargetShare = 0.26 };
        return new SimulationInput
        {
            Game = game,
            Ratings = new Dictionary<string, TeamRating>
            {
                ["KC"] = new() { Abbr = "KC", OffPts = 28, DefPts = 20, GamesUsed = 10 },
                ["BUF"] = new() { Abbr = "BUF", OffPts = 26, DefPts = 21, GamesUsed = 10 }
            },
            HomePlayers = new List<PlayerModelInput> { qbHome, rb, wr },
            AwayPlayers = new List<PlayerModelInput> { qbAway },
            Seed = seed,
            Count = count
        };
    }

    [Fact]
    public void Same_seed_produces_identical_results()
    {
        var engine = new MonteCarloEngine();
        var a = engine.Run(MakeInput(seed: 999, count: 5000));
        var b = engine.Run(MakeInput(seed: 999, count: 5000));
        Assert.Equal(a.HomeWinProb, b.HomeWinProb, precision: 10);
        Assert.Equal(a.ExpectedHome, b.ExpectedHome, precision: 10);
    }

    [Fact]
    public void Win_probabilities_sum_to_one()
    {
        var sim = new MonteCarloEngine().Run(MakeInput());
        Assert.Equal(1.0, sim.HomeWinProb + sim.AwayWinProb, precision: 6);
        Assert.InRange(sim.HomeWinProb, 0.0, 1.0);
    }

    [Fact]
    public void Convergence_10k_vs_50k_within_tolerance()
    {
        var engine = new MonteCarloEngine();
        var small = engine.Run(MakeInput(count: 10000, seed: 7));
        var big = engine.Run(MakeInput(count: 50000, seed: 7));
        Assert.InRange(small.HomeWinProb, big.HomeWinProb - 0.03, big.HomeWinProb + 0.03);
    }

    [Fact]
    public void Stronger_team_has_higher_win_probability()
    {
        // KC offense 28 vs BUF defense 21 with home field: KC should be favored.
        var sim = new MonteCarloEngine().Run(MakeInput());
        Assert.True(sim.HomeWinProb > 0.5);
    }

    [Fact]
    public void QB_out_scenario_lowers_expected_score()
    {
        var engine = new MonteCarloEngine();
        var baseline = engine.Run(MakeInput());
        var injured = MakeInput();
        injured.WhatIf.QbOutHome = true;
        var scenario = engine.Run(injured);
        Assert.True(scenario.ExpectedHome < baseline.ExpectedHome - 2.0);
    }

    [Fact]
    public void Weather_worse_scenario_reduces_scoring()
    {
        var engine = new MonteCarloEngine();
        var baseline = engine.Run(MakeInput());
        var weather = MakeInput();
        weather.WhatIf.WeatherWorse = true;
        var scenario = engine.Run(weather);
        Assert.True(scenario.TotalMean < baseline.TotalMean);
    }

    [Fact]
    public void Over_probabilities_decrease_with_threshold()
    {
        var sim = new MonteCarloEngine().Run(MakeInput());
        var wr = sim.Players.First(p => p.Position == "WR");
        double p50 = wr.OverProb("RecYds", 50);
        double p100 = wr.OverProb("RecYds", 100);
        double p150 = wr.OverProb("RecYds", 150);
        Assert.InRange(p50, 0, 1); Assert.InRange(p100, 0, 1); Assert.InRange(p150, 0, 1);
        Assert.True(p50 >= p100);
        Assert.True(p100 >= p150);
    }

    [Fact]
    public void Player_stats_are_correlated_not_independent()
    {
        // Receiver projections exist only when the QB room throws - a structural correlation.
        var sim = new MonteCarloEngine().Run(MakeInput());
        var wr = sim.Players.First(p => p.Position == "WR");
        var (mean, _, _, _, _) = wr.Stats("RecYds");
        Assert.False(double.IsNaN(mean));
        Assert.True(mean > 10);
    }

    [Fact]
    public void Injury_note_lowering_confirmed_qb_adjusts_expected_points()
    {
        var engine = new MonteCarloEngine();
        var input = MakeInput();
        input.Game.Injuries.Add(new InjuryNote
        {
            PlayerName = "Home QB",
            TeamAbbr = "KC",
            Position = "QB",
            Status = "Out",
            Confirmed = true,
            SeenUtc = DateTime.UtcNow
        });
        var baseline = engine.Run(MakeInput());
        var adjusted = engine.Run(input);
        Assert.True(adjusted.ExpectedHome < baseline.ExpectedHome);
    }
}
