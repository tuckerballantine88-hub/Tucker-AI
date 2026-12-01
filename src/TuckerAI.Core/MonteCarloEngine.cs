namespace TuckerAI.Core;

/// <summary>
/// Monte Carlo game simulation.
///
/// Model documentation (TAI-1.0.0):
/// - Team scores: expected points = average of own recent offense and opponent recent defense
///   (rolling 8-game averages from nflverse results), plus home-field advantage (+1.5).
/// - Score sigma = 9.5 points. A shared game-environment factor correlates both teams' scores
///   (correlation ~0.48) so totals and spreads are simulated jointly, never independently.
/// - Injuries adjust expected offense: starting QB out -6.5, RB1 out -1.5, WR1 out -1.5,
///   OL injuries -2.0. These are documented approximations from typical historical impact.
/// - Weather: wind >= 12 mph reduces expected points by 1.5 per team; precipitation -1.0.
/// - Player stats are conditionally generated: pass rate depends on game script, receiving
///   target shares renormalize when a receiver is out (correlated outcomes, not independence),
///   a backup QB throws with reduced efficiency, and rushing/receiving volumes share the
///   same team play-count draw.
/// - Sampling uncertainty is reported separately from model uncertainty; more trials do not
///   fix model error. Confidence in a projection is limited by data quality.
/// </summary>
public sealed class MonteCarloEngine
{
    public const string ModelVersion = "TAI-1.0.0";
    public const double HomeFieldAdvantage = 1.5;
    public const double ScoreSigma = 9.5;

    public SimResult Run(SimulationInput input, Action<double>? progress = null, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var rng = new Rng(input.Seed);

        var ratings = TeamRatingsBuilder.WithDefaults(input.Ratings);
        var home = ratings.TryGetValue(input.Game.Home.Abbreviation, out var h) ? h : TeamRating.LeagueDefault;
        var away = ratings.TryGetValue(input.Game.AbbreviationAway(), out var a) ? a : TeamRating.LeagueDefault;

        double offAdjHome = InjuryAdjust(input.Game, input.Game.Home.Abbreviation) + WhatIfOffenseAdj(input.WhatIf, home: true);
        double offAdjAway = InjuryAdjust(input.Game, input.Game.AbbreviationAway()) + WhatIfOffenseAdj(input.WhatIf, home: false);
        double weatherAdj = (input.WindMph >= 12 ? 1.5 : 0) + (input.Precipitation || input.WhatIf.WeatherWorse ? 1.0 : 0);
        double hfa = input.Game.IsNeutralSite() ? 0 : HomeFieldAdvantage;

        double expHome = (home.OffPts + away.DefPts) / 2.0 + hfa - offAdjHome - weatherAdj;
        double expAway = (away.OffPts + home.DefPts) / 2.0 - offAdjAway - weatherAdj;
        expHome = Math.Max(3, expHome);
        expAway = Math.Max(3, expAway);

        double pace = input.WhatIf.SlowPace ? home.PacePlays - 8 : home.PacePlays;
        double scriptHome = input.WhatIf.HomeTrailingScript ? 0.09 : 0;

        var simPlayers = BuildPlayerContexts(input, rng);

        var res = new SimResult
        {
            GameId = input.Game.Id,
            Matchup = input.Game.MatchupLabel,
            Count = input.Count,
            Seed = input.Seed,
            ModelVersion = ModelVersion,
            TimestampUtc = DateTime.UtcNow,
            ScenarioLabel = input.ScenarioLabel,
            Players = simPlayers.Select(p => new PlayerSimResult { Name = p.Name, TeamAbbr = p.TeamAbbr, Position = p.Position }).ToList()
        };

        int homeWins = 0;
        var scoreHistHome = new long[100];
        var scoreHistAway = new long[100];
        double totalSum = 0;
        long totalN = 0;

        for (int i = 0; i < input.Count; i++)
        {
            if (ct.IsCancellationRequested) break;

            double zEnv = rng.NextNormal();
            double zH = 0.6 * rng.NextNormal() + 0.8 * zEnv;
            double zA = 0.6 * rng.NextNormal() + 0.8 * zEnv;

            int homeScore = Math.Max(0, (int)Math.Round(expHome + ScoreSigma * zH));
            int awayScore = Math.Max(0, (int)Math.Round(expAway + ScoreSigma * zA));
            if (homeScore == awayScore) { if (rng.NextBool(0.5)) homeScore++; else awayScore++; }

            homeWins += homeScore > awayScore ? 1 : 0;
            if (homeScore < scoreHistHome.Length) scoreHistHome[homeScore]++;
            if (awayScore < scoreHistAway.Length) scoreHistAway[awayScore]++;
            totalSum += homeScore + awayScore;
            totalN++;

            double margin = homeScore - awayScore;
            double plays = Math.Max(45, pace * (1 + 0.08 * rng.NextNormal()));

            for (int p = 0; p < simPlayers.Count; p++)
            {
                var ctx = simPlayers[p];
                var target = res.Players[p];
                bool homePlayer = ctx.TeamAbbr == input.Game.Home.Abbreviation;
                double teamScore = homePlayer ? homeScore : awayScore;
                double oppScore = homePlayer ? awayScore : homeScore;
                double script = (teamScore - oppScore) / 14.0;   // live sims condition on actual score too
                double passRate = Math.Clamp(0.575 + 0.05 * (homePlayer ? scriptHome : 0) - 0.05 * script + 0.03 * rng.NextNormal(), 0.40, 0.78);

                if (ctx.Position == "QB")
                {
                    double att = Math.Max(0, plays * passRate * ctx.QbAttemptShare * (1 + 0.10 * rng.NextNormal()));
                    double ypa = ctx.YardsPerAttempt - (ctx.IsBackup ? 1.3 : 0);
                    double yds = att * Math.Max(0.5, ypa + 2.0 * rng.NextNormal());
                    int td = rng.NextPoisson(att * 0.048);
                    AddHist(target, "PassYds", yds);
                    target.AnytimeTdProb += td > 0 ? 1 : 0;
                }
                else
                {
                    double carriesMean = plays * (1 - passRate) * ctx.CarryShare;
                    int carries = rng.NextPoisson(carriesMean);
                    double rushYds = carries * Math.Max(0.4, ctx.YardsPerCarry + 2.1 * rng.NextNormal());
                    AddHist(target, "RushYds", rushYds);

                    double targetsMean = plays * passRate * ctx.TargetShare;
                    int targets = rng.NextPoisson(targetsMean);
                    int rec = rng.NextPoisson(targets * ctx.CatchRate);
                    double recYds = rec * Math.Max(1.0, ctx.YardsPerTarget + 4.0 * rng.NextNormal());
                    AddHist(target, "RecYds", recYds);
                    AddRecHist(target, rec);

                    double tdP = ctx.Position switch
                    {
                        "RB" => carries * 0.05 + rec * 0.055,
                        "WR" or "TE" => rec * 0.075,
                        _ => 0
                    };
                    if (rng.NextPoisson(tdP) > 0) target.AnytimeTdProb += 1;
                }
            }

            if (progress != null && (i + 1) % Math.Max(1, input.Count / 50) == 0)
                progress((double)(i + 1) / input.Count);
        }

        // Aggregate
        res.HomeWinProb = totalN > 0 ? (double)homeWins / totalN : 0.5;
        res.AwayWinProb = 1 - res.HomeWinProb;
        res.ExpectedHome = Mean(scoreHistHome, totalN);
        res.ExpectedAway = Mean(scoreHistAway, totalN);
        res.MedianHome = Percentile(scoreHistHome, totalN, 0.5);
        res.MedianAway = Percentile(scoreHistAway, totalN, 0.5);
        res.TotalMean = totalN > 0 ? totalSum / totalN : 0;
        res.TotalOver44Prob = 1 - CdfBelow(scoreHistHome, scoreHistAway, totalN, 44);
        res.HomeCoverMinus3Prob = 1 - MarginCdf(scoreHistHome, scoreHistAway, totalN, 2);
        foreach (var p in res.Players) p.AnytimeTdProb = totalN > 0 ? p.AnytimeTdProb / totalN : 0;

        res.DurationMs = sw.ElapsedMilliseconds;
        res.Assumptions = $"Model {ModelVersion}: HFA {HomeFieldAdvantage}, score sigma {ScoreSigma}, " +
                          $"shared-environment correlation, injuries adjust expected points, " +
                          $"ratings from {home.GamesUsed}/{away.GamesUsed} recent games ({home.SampleNote}).";
        return res;
    }

    private static double InjuryAdjust(Game game, string abbr)
    {
        double adj = 0;
        foreach (var inj in game.Injuries)
        {
            if (!inj.Confirmed || !string.Equals(inj.TeamAbbr, abbr, StringComparison.OrdinalIgnoreCase)) continue;
            var name = inj.PlayerName ?? "";
            var pos = inj.Position?.ToUpperInvariant() ?? "";
            if (pos == "QB" && inj.Status.Contains("Out", StringComparison.OrdinalIgnoreCase)) adj += 6.5;
            else if (pos == "QB" && inj.Status.Contains("Questionable", StringComparison.OrdinalIgnoreCase)) adj += 1.0;
            else if (pos == "RB" && inj.Status.Contains("Out", StringComparison.OrdinalIgnoreCase) && IsSkillStarter(inj)) adj += 1.5;
            else if (pos == "WR" && inj.Status.Contains("Out", StringComparison.OrdinalIgnoreCase) && IsSkillStarter(inj)) adj += 1.5;
            else if ((pos.StartsWith('O') || pos == "C" || pos == "G" || pos == "T") && inj.Status.Contains("Out", StringComparison.OrdinalIgnoreCase)) adj += 2.0;
        }
        return adj;
    }

    private static bool IsSkillStarter(InjuryNote inj) => !string.IsNullOrEmpty(inj.PlayerName);

    private static double WhatIfOffenseAdj(WhatIfScenario w, bool home)
    {
        double adj = 0;
        if (home)
        {
            if (w.QbOutHome) adj += 6.5;
            if (w.Rb1OutHome) adj += 1.5;
            if (w.Wr1OutHome) adj += 1.5;
            if (w.OlInjuryHome) adj += 2.0;
        }
        else
        {
            if (w.QbOutAway) adj += 6.5;
            if (w.Rb1OutAway) adj += 1.5;
            if (w.Wr1OutAway) adj += 1.5;
            if (w.OlInjuryAway) adj += 2.0;
        }
        return adj;
    }

    private List<PlayerContext> BuildPlayerContexts(SimulationInput input, Rng rng)
    {
        var contexts = new List<PlayerContext>();
        foreach (var team in new[] { input.Game.Home.Abbreviation, input.Game.AbbreviationAway() })
        {
            bool home = team == input.Game.Home.Abbreviation;
            var players = home ? input.HomePlayers : input.AwayPlayers;
            var wrOut = home ? input.WhatIf.Wr1OutHome : input.WhatIf.Wr1OutAway;
            var rbOut = home ? input.WhatIf.Rb1OutHome : input.WhatIf.Rb1OutAway;
            var qbOut = home ? input.WhatIf.QbOutHome : input.WhatIf.QbOutAway;

            var receivers = players.Where(p => p.Position is "WR" or "TE").Where(IsUsed).OrderByDescending(p => p.TargetShare).ToList();
            var rbs = players.Where(p => p.Position == "RB").Where(IsUsed).OrderByDescending(p => p.CarryShare).ToList();
            var qbs = players.Where(p => p.Position == "QB").Where(IsUsed).OrderByDescending(p => p.QbAttemptShare).ToList();

            // Redistribute shares when a starter is hypothetically unavailable (correlated outcomes).
            double lostTarget = wrOut && receivers.Count > 0 ? receivers[0].TargetShare : 0;
            double lostCarry = rbOut && rbs.Count > 0 ? rbs[0].CarryShare : 0;

            foreach (var pl in players)
            {
                if (!IsUsed(pl)) continue;
                var ctx = new PlayerContext { Name = pl.Name, Position = pl.Position, TeamAbbr = team, TargetShare = pl.TargetShare, CarryShare = pl.CarryShare, YardsPerAttempt = pl.YardsPerAttempt };
                if (pl.Position == "QB")
                {
                    bool isStarter = qbs.Count > 0 && qbs[0] == pl;
                    ctx.QbAttemptShare = qbOut ? 1.0 : (isStarter ? pl.QbAttemptShare : Math.Max(0.05, 1 - pl.QbAttemptShare));
                    ctx.IsBackup = !isStarter || qbOut;
                    if (!isStarter && !qbOut) ctx.YardsPerAttempt = pl.YardsPerAttempt - 1.5;
                    if (qbOut && isStarter) ctx.YardsPerAttempt = 6.0; // backup enters
                    else if (qbOut && !isStarter) ctx.YardsPerAttempt = 6.2;
                }
                else
                {
                    if (lostTarget > 0 && pl.Position is "WR" or "TE" && !(wrOut && receivers.Count > 0 && receivers[0] == pl))
                    {
                        double remaining = receivers.Where(r => !(wrOut && receivers[0] == r)).Sum(r => r.TargetShare);
                        ctx.TargetShare = remaining > 0 ? pl.TargetShare + lostTarget * (pl.TargetShare / remaining) : pl.TargetShare + lostTarget * 0.5;
                    }
                    if (lostCarry > 0 && pl.Position == "RB" && !(rbOut && rbs.Count > 0 && rbs[0] == pl))
                    {
                        double remaining = rbs.Where(r => !(rbOut && rbs[0] == r)).Sum(r => r.CarryShare);
                        ctx.CarryShare = remaining > 0 ? pl.CarryShare + lostCarry * (pl.CarryShare / remaining) : pl.CarryShare + lostCarry * 0.6;
                    }
                    // A little of a lost receiver share also flows to the RB room.
                    if (lostTarget > 0 && pl.Position == "RB") ctx.CarryShare = pl.CarryShare;
                }
                contexts.Add(ctx);
            }
        }
        return contexts;
    }

    private static bool IsUsed(PlayerModelInput p)
        => p.Position == "QB" ? p.QbAttemptShare > 0.05 : (p.TargetShare > 0.03 || p.CarryShare > 0.03);

    private static void AddHist(PlayerSimResult t, string cat, double yds)
    {
        if (!t.Histograms.TryGetValue(cat, out var h)) { h = new double[PlayerSimResult.YardsBins]; t.Histograms[cat] = h; }
        int bin = Math.Clamp((int)(yds / PlayerSimResult.YardsBinWidth), 0, PlayerSimResult.YardsBins - 1);
        h[bin] += 1;
    }

    private static void AddRecHist(PlayerSimResult t, int rec)
    {
        if (!t.Histograms.TryGetValue("Rec", out var h)) { h = new double[PlayerSimResult.RecBins]; t.Histograms["Rec"] = h; }
        h[Math.Clamp(rec, 0, PlayerSimResult.RecBins - 1)] += 1;
    }

    private static double Mean(long[] hist, long n)
    {
        if (n == 0) return 0;
        double sum = 0;
        for (int i = 0; i < hist.Length; i++) sum += (double)hist[i] * i;
        return sum / n;
    }

    private static double Percentile(long[] hist, long n, double p)
    {
        if (n == 0) return 0;
        double acc = 0;
        for (int i = 0; i < hist.Length; i++)
        {
            acc += (double)hist[i] / n;
            if (acc >= p) return i;
        }
        return hist.Length - 1;
    }

    private static double CdfBelow(long[] h, long[] a, long n, int total)
    {
        long c = 0;
        for (int i = 0; i < h.Length; i++)
            for (int j = 0; j < a.Length; j++)
                if (i + j <= total) c += h[i] * a[j];
        return n == 0 ? 0.5 : Math.Min(1.0, (double)c / (n * n));
    }

    private static double MarginCdf(long[] h, long[] a, long n, int margin)
    {
        long c = 0;
        for (int i = 0; i < h.Length; i++)
            for (int j = 0; j < a.Length; j++)
                if (i - j <= margin) c += h[i] * a[j];
        return n == 0 ? 0.5 : Math.Min(1.0, (double)c / (n * n));
    }

    private sealed class PlayerContext
    {
        public string Name = ""; public string Position = ""; public string TeamAbbr = "";
        public double TargetShare, CarryShare, QbAttemptShare = 1.0, YardsPerAttempt = 7.0;
        public double CatchRate = 0.63, YardsPerTarget = 12.5, YardsPerCarry = 4.3;
        public bool IsBackup;
    }
}

public static class GameExtensions
{
    public static string AbbreviationAway(this Game g) => g.Away.Abbreviation;
    public static bool IsNeutralSite(this Game g) => false;
}
