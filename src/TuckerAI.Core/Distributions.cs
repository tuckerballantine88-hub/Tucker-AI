namespace TuckerAI.Core;

public static class Distributions
{
    /// <summary>Normal CDF (Abramowitz &amp; Stegun 7.1.26 approximation).</summary>
    public static double NormalCdf(double x)
    {
        double t = 1.0 / (1.0 + 0.2316419 * Math.Abs(x));
        double d = 0.3989422804014327 * Math.Exp(-x * x / 2.0);
        double p = d * t * (0.319381530 + t * (-0.356563782 + t * (1.781477937 + t * (-1.821255978 + t * 1.330274429))));
        return x >= 0 ? 1 - p : p;
    }

    public static double ProbAbove(double threshold, double mean, double sd)
    {
        if (sd <= 0) return threshold < mean ? 1.0 : 0.0;
        return 1.0 - NormalCdf((threshold - mean) / sd);
    }

    /// <summary>Wilson 95% confidence interval for a proportion (honest sample-size-aware interval).</summary>
    public static (double lo, double hi) WilsonInterval(int successes, int trials, double z = 1.96)
    {
        if (trials <= 0) return (0, 1);
        double p = (double)successes / trials;
        double n = trials;
        double denom = 1 + z * z / n;
        double center = (p + z * z / (2 * n)) / denom;
        double half = z * Math.Sqrt(p * (1 - p) / n + z * z / (4 * n * n)) / denom;
        return (Math.Max(0, center - half), Math.Min(1, center + half));
    }

    public static double ClampProb(double p) => Math.Clamp(p, 0.0001, 0.9999);

    public static double BrierScore(IEnumerable<(double prob, bool hit)> items)
    {
        int n = 0; double sum = 0;
        foreach (var (prob, hit) in items)
        {
            double y = hit ? 1 : 0;
            sum += (prob - y) * (prob - y);
            n++;
        }
        return n == 0 ? double.NaN : sum / n;
    }

    public static double LogLoss(IEnumerable<(double prob, bool hit)> items)
    {
        int n = 0; double sum = 0;
        foreach (var (prob, hit) in items)
        {
            double p = ClampProb(prob);
            double y = hit ? 1 : 0;
            sum += -(y * Math.Log(p) + (1 - y) * Math.Log(1 - p));
            n++;
        }
        return n == 0 ? double.NaN : sum / n;
    }
}
