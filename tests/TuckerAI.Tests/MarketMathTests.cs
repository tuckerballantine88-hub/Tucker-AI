using TuckerAI.Core;
using Xunit;

namespace TuckerAI.Tests;

public class MarketMathTests
{
    [Fact]
    public void Implied_prob_converts_price()
    {
        Assert.Equal(0.62, MarketMath.ImpliedProb(62), precision: 4);
        Assert.Equal(0.0, MarketMath.ImpliedProb(0));
        Assert.Equal(1.0, MarketMath.ImpliedProb(100));
    }

    [Fact]
    public void Fee_is_positive_and_maximized_near_even_money()
    {
        double fee50 = MarketMath.FeeCents(50);
        double fee95 = MarketMath.FeeCents(95);
        Assert.True(fee50 > fee95);
        Assert.True(fee50 > 0);
    }

    [Fact]
    public void Ev_positive_when_model_above_price()
    {
        double ev = MarketMath.EvYesCents(modelProb: 0.70, priceCents: 55);
        Assert.True(ev > 0);
        double ev2 = MarketMath.EvYesCents(modelProb: 0.40, priceCents: 55);
        Assert.True(ev2 < 0);
    }

    [Fact]
    public void Edge_equals_probability_gap_in_price_points()
    {
        Assert.Equal(15.0, MarketMath.EdgeCents(0.60, 45), precision: 4);
    }

    [Fact]
    public void Kelly_never_negative_and_reduced_by_fraction()
    {
        double full = MarketMath.KellyFractionOfBankroll(0.7, 50, fraction: 1.0);
        double quarter = MarketMath.KellyFractionOfBankroll(0.7, 50, fraction: 0.25);
        Assert.True(full > 0);
        Assert.Equal(full * 0.25, quarter, precision: 8);
        Assert.Equal(0, MarketMath.KellyFractionOfBankroll(0.3, 50), precision: 8);
    }

    [Fact]
    public void Classify_requires_liquidity_and_reasonable_spread()
    {
        // Wide spread -> No Bet even with a big edge.
        Assert.Equal("No Bet", MarketMath.Classify(0.8, 45, spreadCents: 12, volume: 50000, live: false));
        // Illiquid -> No Bet.
        Assert.Equal("No Bet", MarketMath.Classify(0.8, 45, spreadCents: 2, volume: 10, live: false));
        // Good edge, good liquidity, tight spread -> qualifies.
        var cls = MarketMath.Classify(0.8, 45, spreadCents: 3, volume: 50000, live: false);
        Assert.True(cls == "Strong Candidate" || cls == "Worth Investigating", $"unexpected classification: {cls}");
        // No edge -> No Bet.
        Assert.Equal("No Bet", MarketMath.Classify(0.45, 45, spreadCents: 3, volume: 50000, live: false));
    }
}

public class UsageEstimatorTests
{
    [Fact]
    public void Qb_projection_uses_attempts_and_yards_per_attempt()
    {
        var player = new PlayerProfile { Name = "Test QB", Position = "QB", TeamAbbr = "KC" };
        var lines = Enumerable.Range(0, 5).Select(_ => new PlayerGameLine { PassAtt = 36, PassYds = 270 }).ToList();
        var input = UsageEstimator.FromGameLines(player, lines);
        Assert.NotNull(input);
        Assert.Equal(1.0, input!.QbAttemptShare);
        Assert.Equal(7.5, input.YardsPerAttempt, precision: 4);
    }

    [Fact]
    public void Receiver_projection_uses_targets()
    {
        var player = new PlayerProfile { Name = "Test WR", Position = "WR", TeamAbbr = "KC" };
        var lines = Enumerable.Range(0, 5).Select(_ => new PlayerGameLine { Targets = 10, Rec = 6, RecYds = 90 }).ToList();
        var input = UsageEstimator.FromGameLines(player, lines);
        Assert.NotNull(input);
        Assert.Equal(10 / UsageEstimator.LeagueTeamTargets, input!.TargetShare, precision: 4);
        Assert.Equal(0.6, input.CatchRate, precision: 4);
        Assert.Equal(15.0, input.YardsPerTarget, precision: 4);
    }

    [Fact]
    public void No_data_returns_null_not_zero()
    {
        var player = new PlayerProfile { Name = "Unknown", Position = "WR", TeamAbbr = "KC" };
        Assert.Null(UsageEstimator.FromGameLines(player, new List<PlayerGameLine>()));
    }
}
