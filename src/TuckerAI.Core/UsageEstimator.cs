namespace TuckerAI.Core;

/// <summary>
/// Builds usage-based player model inputs from recent game logs.
/// League-average baselines are documented approximations; when a player has no data,
/// the caller must show "insufficient data" rather than a zero projection.
/// </summary>
public static class UsageEstimator
{
    public const double LeagueQbAttempts = 35.0;
    public const double LeagueTeamCarries = 26.0;
    public const double LeagueTeamTargets = 36.0;

    public static PlayerModelInput? FromGameLines(PlayerProfile player, List<PlayerGameLine> lines)
    {
        if (lines == null || lines.Count == 0) return null;
        var recent = lines.OrderBy(l => l.DateUtc).TakeLast(5).ToList();
        var pos = player.Position?.ToUpperInvariant() ?? "";

        var input = new PlayerModelInput
        {
            Name = player.Name,
            Position = pos,
            TeamAbbr = player.TeamAbbr,
            IsStarter = recent.Count >= 3
        };

        switch (pos)
        {
            case "QB":
            {
                var withAtt = recent.Where(l => l.PassAtt > 0).ToList();
                if (withAtt.Count == 0) return null;
                input.QbAttemptShare = 1.0;
                input.YardsPerAttempt = withAtt.Where(l => l.PassAtt > 0).Average(l => (double)l.PassYds / l.PassAtt);
                input.TargetShare = recent.Average(l => (double)l.RushAtt) / LeagueTeamCarries * 0.6; // QB rushes use carry share slot
                input.CarryShare = recent.Average(l => (double)l.RushAtt) / LeagueTeamCarries;
                input.YardsPerCarry = Math.Max(1.0, SafeDiv(recent.Where(l => l.RushAtt > 0).Sum(l => l.RushYds), recent.Where(l => l.RushAtt > 0).Sum(l => l.RushAtt), 4.0));
                break;
            }
            case "RB":
            {
                input.CarryShare = recent.Average(l => (double)l.RushAtt) / LeagueTeamCarries;
                input.YardsPerCarry = Math.Max(1.0, SafeDiv(recent.Sum(l => l.RushYds), recent.Sum(l => l.RushAtt), 4.0));
                input.TargetShare = recent.Average(l => (double)l.Targets) / LeagueTeamTargets;
                input.YardsPerTarget = Math.Max(3.0, SafeDiv(recent.Sum(l => l.RecYds), recent.Sum(l => l.Rec), 8.0));
                break;
            }
            case "WR":
            case "TE":
            {
                input.TargetShare = recent.Average(l => (double)l.Targets) / LeagueTeamTargets;
                input.CatchRate = SafeDiv(recent.Sum(l => l.Rec), recent.Sum(l => l.Targets), 0.63);
                input.YardsPerTarget = Math.Max(3.0, SafeDiv(recent.Sum(l => l.RecYds), recent.Sum(l => l.Rec), 12.5));
                input.CarryShare = recent.Average(l => (double)l.RushAtt) / LeagueTeamCarries;
                input.YardsPerCarry = Math.Max(1.0, SafeDiv(recent.Sum(l => l.RushYds), recent.Sum(l => l.RushAtt), 4.5));
                break;
            }
            default:
                input.TargetShare = recent.Average(l => (double)l.Targets) / LeagueTeamTargets;
                input.CarryShare = recent.Average(l => (double)l.RushAtt) / LeagueTeamCarries;
                break;
        }

        input.TargetShare = Math.Clamp(input.TargetShare, 0, 0.5);
        input.CarryShare = Math.Clamp(input.CarryShare, 0, 0.85);
        input.QbAttemptShare = Math.Clamp(input.QbAttemptShare, 0.05, 1.0);
        return input;
    }

    private static double SafeDiv(double a, double b, double fallback)
        => b > 0 ? a / b : fallback;
}
