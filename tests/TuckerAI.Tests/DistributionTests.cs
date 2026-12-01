using TuckerAI.Core;
using Xunit;

namespace TuckerAI.Tests;

public class DistributionTests
{
    [Fact]
    public void NormalCdf_matches_known_values()
    {
        Assert.Equal(0.5, Distributions.NormalCdf(0), precision: 2);
        Assert.Equal(0.8413, Distributions.NormalCdf(1.0), precision: 3);
        Assert.Equal(0.9772, Distributions.NormalCdf(2.0), precision: 3);
        Assert.Equal(0.1587, Distributions.NormalCdf(-1.0), precision: 3);
    }

    [Fact]
    public void ProbAbove_is_consistent_with_cdf()
    {
        // P(X > 10) where X ~ N(8, 4): z = (10-8)/4 = 0.5, so 1 - Phi(0.5) ~ 0.3085.
        double p = Distributions.ProbAbove(10, 8, 4);
        Assert.InRange(p, 0.30, 0.32);
    }

    [Fact]
    public void Poisson_sampler_converges_to_lambda()
    {
        var rng = new Rng(42);
        const double lambda = 4.5;
        const int n = 40000;
        double sum = Enumerable.Range(0, n).Sum(_ => rng.NextPoisson(lambda));
        double mean = sum / n;
        Assert.InRange(mean, lambda * 0.97, lambda * 1.03);
    }

    [Fact]
    public void NegativeBinomial_is_overdispersed_vs_Poisson()
    {
        var rng = new Rng(7);
        const double mean = 10;
        double sum = 0, sumSq = 0;
        const int n = 40000;
        for (int i = 0; i < n; i++)
        {
            int v = rng.NextNegativeBinomial(mean, 2.0);
            sum += v; sumSq += (double)v * v;
        }
        double variance = sumSq / n - Math.Pow(sum / n, 2);
        // NB(mean, r=2) variance = mean + mean^2/2 = 60
        Assert.InRange(variance, 50, 70);
    }

    [Fact]
    public void WilsonInterval_narrows_with_sample_size()
    {
        var (loSmall, hiSmall) = Distributions.WilsonInterval(6, 10);
        var (loBig, hiBig) = Distributions.WilsonInterval(60, 100);
        Assert.True(hiSmall - loSmall > hiBig - loBig);
    }

    [Fact]
    public void Brier_and_logloss_hit_their_reference_values()
    {
        double brier = Distributions.BrierScore(new[] { (0.5, true), (0.5, false) });
        Assert.Equal(0.25, brier, precision: 4);
        Assert.Equal(0, Distributions.BrierScore(new[] { (1.0, true) }), precision: 4);
        Assert.True(Distributions.LogLoss(new[] { (0.5, true) }) < Distributions.LogLoss(new[] { (0.1, true) }));
    }
}
