namespace TuckerAI.Core;

/// <summary>SplitMix64 RNG. Seeded and reproducible: same seed, same simulation.</summary>
public sealed class Rng
{
    private ulong _state;
    public long Seed { get; }

    public Rng(long seed)
    {
        Seed = seed;
        _state = (ulong)seed;
        // warm up
        for (int i = 0; i < 8; i++) NextUInt64();
    }

    public ulong NextUInt64()
    {
        _state += 0x9E3779B97F4A7C15UL;
        ulong z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / 9007199254740992.0); // [0,1)

    /// <summary>Standard normal via Box-Muller.</summary>
    public double NextNormal()
    {
        double u1 = 1.0 - NextDouble();
        double u2 = NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    /// <summary>Poisson sampler (Knuth for small lambda, normal approx for large).</summary>
    public int NextPoisson(double lambda)
    {
        if (lambda <= 0) return 0;
        if (lambda > 30)
        {
            int v = (int)Math.Round(lambda + Math.Sqrt(lambda) * NextNormal());
            return Math.Max(0, v);
        }
        double L = Math.Exp(-lambda);
        int k = 0;
        double p = 1.0;
        do { k++; p *= NextDouble(); } while (p > L && k < 1000);
        return k - 1;
    }

    /// <summary>Gamma sampler (Marsaglia-Tsang), shape &gt; 0.</summary>
    public double NextGamma(double shape)
    {
        if (shape < 1.0)
        {
            double u = NextDouble();
            return NextGamma(shape + 1.0) * Math.Pow(u, 1.0 / shape);
        }
        double d = shape - 1.0 / 3.0;
        double c = 1.0 / Math.Sqrt(9.0 * d);
        while (true)
        {
            double x = NextNormal();
            double v = 1.0 + c * x;
            if (v <= 0) continue;
            v = v * v * v;
            double u = NextDouble();
            if (u < 1 - 0.0331 * x * x * x * x) return d * v;
            if (Math.Log(u) < 0.5 * x * x + d * (1 - v + Math.Log(v))) return d * v;
        }
    }

    /// <summary>Negative binomial via gamma-Poisson mixture (overdispersed counts).</summary>
    public int NextNegativeBinomial(double mean, double dispersion)
    {
        if (mean <= 0 || dispersion <= 0) return 0;
        double r = dispersion;
        double p = r / (r + mean);
        double gamma = NextGamma(r);
        double lambda = gamma * (1 - p) / Math.Max(p, 1e-9);
        return NextPoisson(lambda);
    }

    public bool NextBool(double pTrue) => NextDouble() < pTrue;
}
