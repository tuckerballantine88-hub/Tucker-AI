namespace TuckerAI.Core;

/// <summary>
/// Scans available markets against model probabilities and produces Tucker's Top Picks.
/// Never manufactures picks: when nothing qualifies, the output says so honestly.
/// Comparisons only match equivalent contract outcomes; unverified prices are never used.
/// </summary>
public static class OpportunityScanner
{
    public static List<OpportunityItem> ScanGame(Game game, SimResult sim, List<KalshiMarket> markets, bool live)
    {
        var results = new List<OpportunityItem>();
        if (sim == null || markets.Count == 0) return results;

        foreach (var m in markets)
        {
            if (m.Status != "open") continue;
            double ask = double.TryParse(m.YesAsk, out var a) ? a : 0;
            if (ask <= 0 || ask > 100) continue;               // need an executable price
            if (!KalshiClient.TickerMentionsGame(m.Ticker, game)) continue;

            // Moneyline-style contracts ("Will X beat Y"). Other settlement types are skipped.
            var title = m.Title ?? "";
            bool homeBeats = title.Contains(game.Home.Abbreviation, StringComparison.OrdinalIgnoreCase);
            bool awayBeats = title.Contains(game.Away.Abbreviation, StringComparison.OrdinalIgnoreCase);
            if (!homeBeats && !awayBeats) continue;

            double modelProb = homeBeats ? sim.HomeWinProb : sim.AwayWinProb;
            string selection = homeBeats ? $"YES: {game.Home.Abbreviation} wins" : $"YES: {game.Away.Abbreviation} wins";
            results.Add(BuildItem(game.MatchupLabel, "Game winner (YES)", selection, modelProb, ask, m, live,
                game.Home.Name, sim));
        }
        return results;
    }

    public static List<OpportunityItem> ScanPlayerProps(Game game, SimResult sim, List<KalshiMarket> markets, bool live)
    {
        var results = new List<OpportunityItem>();
        if (sim == null) return results;

        foreach (var m in markets)
        {
            if (m.Status != "open") continue;
            double ask = double.TryParse(m.YesAsk, out var a) ? a : 0;
            if (ask <= 0 || ask > 100) continue;

            var parsed = PropParser.Parse(m.Title ?? "");
            if (parsed == null) continue;
            if (!KalshiClient.TickerMentionsTeam(m.Ticker, game.Home.Abbreviation) &&
                !KalshiClient.TickerMentionsTeam(m.Ticker, game.Away.Abbreviation)) continue;

            var player = sim.Players.FirstOrDefault(p =>
                (parsed.PlayerName.Contains(p.Name.Split(' ').Last(), StringComparison.OrdinalIgnoreCase)) &&
                (game.Home.Abbreviation.Equals(p.TeamAbbr, StringComparison.OrdinalIgnoreCase) ||
                 game.Away.Abbreviation.Equals(p.TeamAbbr, StringComparison.OrdinalIgnoreCase)));
            if (player == null) continue;

            var (cat, label) = parsed.Category switch
            {
                "PassYds" => ("PassYds", "passing yards"),
                "RushYds" => ("RushYds", "rushing yards"),
                "RecYds" => ("RecYds", "receiving yards"),
                _ => ("Rec", "receptions")
            };
            double modelOver = player.OverProb(cat, parsed.Threshold);
            if (double.IsNaN(modelOver)) continue;

            string selection;
            double modelProb;
            if (parsed.Over)
            {
                selection = $"YES: {player.Name} over {parsed.Threshold} {label}";
                modelProb = modelOver;
            }
            else
            {
                selection = $"YES: {player.Name} under {parsed.Threshold} {label}";
                modelProb = 1 - modelOver;
            }

            var item = BuildItem(game.MatchupLabel, $"Player prop ({label})", selection, modelProb, ask, m, live,
                player.Name, sim);
            item.EvidenceFor.Add($"{player.Name} recent usage: {FormatUsage(sim, player.Name)}");
            results.Add(item);
        }
        return results;
    }

    private static string FormatUsage(SimResult sim, string name)
    {
        var p = sim.Players.FirstOrDefault(x => x.Name == name);
        if (p == null) return "n/a";
        var (m, sd, p50, p10, p90) = p.Stats("PassYds");
        if (!double.IsNaN(m) && m > 5) return $"projected {m:F0} passing yards (P10-P90: {p10:F0}-{p90:F0})";
        (m, sd, p50, p10, p90) = p.Stats("RushYds");
        if (!double.IsNaN(m) && m > 5) return $"projected {m:F0} rushing yards (P10-P90: {p10:F0}-{p90:F0})";
        (m, sd, p50, p10, p90) = p.Stats("RecYds");
        if (!double.IsNaN(m) && m > 5) return $"projected {m:F0} receiving yards (P10-P90: {p10:F0}-{p90:F0})";
        return "n/a";
    }

    private static OpportunityItem BuildItem(string game, string market, string selection, double modelProb,
        double askCents, KalshiMarket m, bool live, string playerOrTeam, SimResult sim)
    {
        // Uncertainty penalty: shrink the model toward 50% when data is thin or live.
        double shrunk = live ? modelProb * 0.9 + 0.05 : modelProb;
        double implied = MarketMath.ImpliedProb(askCents);
        double edge = MarketMath.EdgeCents(shrunk, askCents);
        double ev = MarketMath.EvYesCents(shrunk, askCents);
        string classification = MarketMath.Classify(shrunk, askCents, m.SpreadCents, m.VolumeLong, live);

        var item = new OpportunityItem
        {
            Game = game,
            Market = market,
            Selection = selection,
            ModelProb = shrunk,
            MarketImpliedProb = implied,
            EdgeCents = edge,
            EvPer100 = ev,
            Classification = classification,
            LiquidityVolume = m.VolumeLong,
            Live = live,
            PlayerOrTeam = playerOrTeam,
            Why = classification == "No Bet"
                ? $"The model estimates {shrunk:P0} while the executable price implies {implied:P0}; after fees and spread this is not a convincing edge."
                : $"The model estimates {shrunk:P0} from {sim.Count:N0} simulations, while the executable ask price implies {implied:P0}. Estimated edge: {edge:F1} price points."
        };
        if (classification != "No Bet")
        {
            item.EvidenceFor.Add(item.Why);
            item.EvidenceFor.Add($"Liquidity: {m.VolumeLong:N0} contracts traded, spread {m.SpreadCents:F0}c");
            item.EvidenceAgainst.Add("Any projection is an estimate; simulations cannot guarantee outcomes.");
            item.BiggestRisk = live
                ? "Remaining-game projection uncertainty: game script can change quickly."
                : "Model error dominates sampling error; injury news can move this materially.";
        }
        return item;
    }

    /// <summary>Rank all candidates. Strong first, then worth investigating, then nothing.</summary>
    public static List<OpportunityItem> Rank(IEnumerable<OpportunityItem> candidates)
        => candidates
            .Where(c => c.Classification != "No Bet")
            .OrderByDescending(c => c.EvPer100)
            .Take(25)
            .ToList();
}

/// <summary>Parses Kalshi player-prop titles like "Will J. Smith record over 75.5 receiving yards?".</summary>
public static class PropParser
{
    public sealed record Prop(string PlayerName, string Category, double Threshold, bool Over);

    public static Prop? Parse(string title)
    {
        if (string.IsNullOrEmpty(title)) return null;
        var t = title.ToLowerInvariant();

        string cat;
        if (t.Contains("passing yards")) cat = "PassYds";
        else if (t.Contains("rushing yards")) cat = "RushYds";
        else if (t.Contains("receiving yards")) cat = "RecYds";
        else if (t.Contains("receptions") || t.Contains("catches")) cat = "Rec";
        else return null;

        bool over = t.Contains(" over ");
        if (!over && !t.Contains(" under ")) return null;

        // threshold: first number containing ".5" or any number after over/under
        var words = title.Split(' ');
        double threshold = double.NaN;
        for (int i = 0; i < words.Length; i++)
        {
            if ((words[i].Equals("over", StringComparison.OrdinalIgnoreCase) || words[i].Equals("under", StringComparison.OrdinalIgnoreCase))
                && i + 1 < words.Length && double.TryParse(words[i + 1].TrimEnd('?'), out var v))
            {
                threshold = v;
                break;
            }
        }
        if (double.IsNaN(threshold)) return null;

        // Player name: words between "will" and "record"/verb.
        var nameWords = new List<string>();
        bool collecting = false;
        foreach (var w in words)
        {
            var lw = w.ToLowerInvariant().Trim('?', '.', ',');
            if (lw == "will") { collecting = true; continue; }
            if (collecting)
            {
                if (lw is "record" or "throw" or "rush" or "have" or "get" or "amass" or "total") break;
                if (char.IsLetter(lw[0])) nameWords.Add(lw);
            }
        }
        var name = string.Join(" ", nameWords);
        if (name.Length < 3) return null;
        return new Prop(name, cat, threshold, over);
    }
}
