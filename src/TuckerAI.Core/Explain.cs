using System.Text;

namespace TuckerAI.Core;

/// <summary>
/// Plain-English explanations written for a beginner: which team the model favours,
/// how confident that pick is, and why. Every number here comes from the
/// documented simulation engine - these are estimates, never guarantees.
/// </summary>
public static class Explain
{
    /// <summary>HIGH / MODERATE / SLIGHT / COIN FLIP for a pick probability.</summary>
    public static string ConfidenceLabel(double confidence) => confidence switch
    {
        >= 0.70 => "HIGH",
        >= 0.60 => "MODERATE",
        >= 0.55 => "SLIGHT",
        _ => "COIN FLIP"
    };

    public static string Pick(Game game, SimResult sim)
    {
        bool home = sim.HomeWinProb >= 0.5;
        double confidence = home ? sim.HomeWinProb : sim.AwayWinProb;
        string winner = home ? game.Home.Abbreviation : game.Away.Abbreviation;
        string loser = home ? game.Away.Abbreviation : game.Home.Abbreviation;
        return $"{ConfidenceLabel(confidence)} CONFIDENCE: {winner} to beat {loser}  ({confidence:P0})";
    }

    public static string Why(Game game, SimResult sim, int injuryCount = 0)
    {
        bool home = sim.HomeWinProb >= 0.5;
        double confidence = home ? sim.HomeWinProb : sim.AwayWinProb;
        string winner = home ? game.Home.Abbreviation : game.Away.Abbreviation;

        var sb = new StringBuilder();
        sb.AppendLine($"What Tucker did: replayed {game.MatchupLabel} {sim.Count:N0} times, " +
                      "each replay with slightly different conditions, then counted the wins.");
        sb.AppendLine($"Expected score: {game.Away.Abbreviation} {sim.ExpectedAway:F0} - {game.Home.Abbreviation} {sim.ExpectedHome:F0}. " +
                      $"Most likely scores were around {sim.MedianAway:F0}-{sim.MedianHome:F0}, with a total near {sim.TotalMean:F0} points.");
        sb.AppendLine($"{winner} came out ahead in {(confidence):P0} of those replays - that share is the confidence above. " +
                      ConfidenceLabel(confidence) switch
                      {
                          "HIGH" => "A high-confidence pick means the edge held up across almost every replay.",
                          "MODERATE" => "A moderate pick means the edge was real but not overwhelming.",
                          "SLIGHT" => "A slight pick is close: treat it as a hunch, not a strong call.",
                          _ => "This one is basically a coin flip - Tucker would not lean on it."
                      });
        sb.AppendLine(injuryCount > 0
            ? $"Injuries already counted: {injuryCount} official or reported designations in this game."
            : "No injury designations were in the data for this game yet.");
        sb.AppendLine("What this is not: a promise. More replays sharpen the maths, but injuries, weather and how the game " +
                      "actually plays out can always change the result.");
        return sb.ToString();
    }

    /// <summary>One short line for a card or a list row.</summary>
    public static string Short(Game game, SimResult sim)
    {
        bool home = sim.HomeWinProb >= 0.5;
        double confidence = home ? sim.HomeWinProb : sim.AwayWinProb;
        return $"{game.MatchupLabel}: {(home ? game.Home.Abbreviation : game.Away.Abbreviation)} {confidence:P0} " +
               $"({ConfidenceLabel(confidence).ToLowerInvariant()}) - expected {sim.ExpectedAway:F0}-{sim.ExpectedHome:F0}";
    }
}
