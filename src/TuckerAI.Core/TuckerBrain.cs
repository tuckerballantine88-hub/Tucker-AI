using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace TuckerAI.Core;

/// <summary>
/// Tucker's brain. Local AI via Ollama (http://localhost:11434) when installed;
/// otherwise Guide Mode: a deterministic, retrieval-grounded assistant that answers
/// only from actual application data and says so when it does not know.
/// The statistical engine - never the AI model - produces all probabilities.
/// </summary>
public sealed class TuckerBrain
{
    private readonly DataHub _hub;
    private readonly Database _db;
    public string OllamaUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "llama3.1:8b";

    public TuckerBrain(DataHub hub, Database db) { _hub = hub; _db = db; }

    public bool OllamaAvailable { get; private set; }
    public List<string> AvailableModels { get; private set; } = new();
    public string ActiveMode => OllamaAvailable ? $"Local model: {Model} (Ollama)" : "Guide Mode (offline, data-grounded)";

    public async Task DetectOllamaAsync(CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            var doc = await http.GetFromJsonAsync<JsonElement>($"{OllamaUrl}/api/tags", ct).ConfigureAwait(false);
            AvailableModels = Json.Array(doc, "models").EnumerateArray().Select(m => Json.S(m, "name")).Where(s => s.Length > 0).ToList();
            OllamaAvailable = AvailableModels.Count > 0;
            if (OllamaAvailable && !AvailableModels.Any(m => m.StartsWith(Model, StringComparison.Ordinal)))
                Model = AvailableModels[0];
        }
        catch (Exception)
        {
            OllamaAvailable = false;
            AvailableModels = new List<string>();
        }
    }

    private const string SystemPrompt = """
        You are Tucker, the friendly NFL research assistant inside the Tucker AI application.
        Your job: explain statistics, predictions, simulations, injuries and market information in
        plain, beginner-friendly language.

        Rules you must always follow:
        - Use only the APPLICATION DATA provided in messages. Never invent scores, injuries,
          prices, probabilities or news. If something is not in the data, say you do not have it.
        - Distinguish verified facts (from data sources), statistical estimates (model output),
          and your own interpretation.
        - Never guarantee any outcome. Never encourage betting. Wagers are always the user's decision.
        - Probabilities are estimates; simulations cannot predict the future with certainty.
        - Be warm, concise and clear. You may suggest which app page to open next.
        """;

    public async Task<string> AnswerAsync(string question, CancellationToken ct = default)
    {
        var context = BuildContext();
        if (OllamaAvailable)
        {
            try
            {
                var answer = await OllamaChatAsync(question, context, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(answer)) return answer;
            }
            catch (Exception)
            {
                // fall through to Guide Mode
            }
        }
        return GuideMode.Answer(question, _hub, _db);
    }

    public async Task<string> AnalyzeGameAsync(Game game, SimResult? sim, CancellationToken ct = default)
    {
        var context = BuildContext(game, sim);
        if (OllamaAvailable)
        {
            try
            {
                var answer = await OllamaChatAsync($"Give me your game analysis for {game.MatchupLabel}. What is happening, what does the model expect, and what uncertainties remain?", context, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(answer)) return answer;
            }
            catch (Exception) { }
        }
        return GuideMode.DescribeGame(game, sim, _hub);
    }

    private async Task<string> OllamaChatAsync(string question, string context, CancellationToken ct)
    {
        var payload = new
        {
            model = Model,
            stream = false,
            messages = new object[]
            {
                new { role = "system", content = SystemPrompt },
                new { role = "user", content = $"APPLICATION DATA (may be empty if sources are offline):\n{context}\n\nUSER QUESTION: {question}" }
            }
        };
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        var resp = await http.PostAsJsonAsync($"{OllamaUrl}/api/chat", payload, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return Json.S(Json.Obj(doc.RootElement, "message"), "content");
    }

    public string BuildContext(Game? game = null, SimResult? sim = null)
    {
        var sb = new StringBuilder();
        var games = game is null ? _hub.Scoreboard : new List<Game> { game };
        sb.AppendLine($"Timestamp: {DateTime.UtcNow:u}");
        sb.AppendLine($"Data source health: {_hub.HealthSummary()}");
        if (_hub.Ratings.Count > 0)
            sb.AppendLine($"Team ratings available for {_hub.Ratings.Count(r => r.Value.GamesUsed > 0)} teams (nflverse rolling averages).");
        foreach (var g in games.Take(10))
        {
            sb.AppendLine($"Game {g.MatchupLabel}: {g.Status}, {g.HomeScore}-{g.AwayScore} {g.Quarter} {g.Clock}, kickoff {g.StartTimeUtc:u}".TrimEnd());
            foreach (var inj in g.Injuries.Take(6))
                sb.AppendLine($"  Injury: {inj.PlayerName} ({inj.TeamAbbr} {inj.Position}) - {inj.Status} [{(inj.Confirmed ? "official designation" : "unconfirmed")}]");
        }
        if (sim != null)
        {
            sb.AppendLine($"Model simulation ({sim.Count:N0} trials, model {sim.ModelVersion}, seed {sim.Seed}):");
            sb.AppendLine($"  {sim.Matchup}: home win {sim.HomeWinProb:P0}, expected {sim.ExpectedHome:F1}-{sim.ExpectedAway:F1}, total {sim.TotalMean:F1}");
            foreach (var p in sim.Players.Take(12))
            {
                var (m, sd, p50, p10, p90) = p.Stats("PassYds");
                if (!double.IsNaN(m) && m > 10) { sb.AppendLine($"  {p.Name} ({p.Position}): projected {m:F0} pass yds (P10-P90 {p10:F0}-{p90:F0})"); continue; }
                (m, sd, p50, p10, p90) = p.Stats("RushYds");
                if (!double.IsNaN(m) && m > 8) { sb.AppendLine($"  {p.Name} ({p.Position}): projected {m:F0} rush yds (P10-P90 {p10:F0}-{p90:F0})"); continue; }
                (m, sd, p50, p10, p90) = p.Stats("RecYds");
                if (!double.IsNaN(m) && m > 8) sb.AppendLine($"  {p.Name} ({p.Position}): projected {m:F0} rec yds (P10-P90 {p10:F0}-{p90:F0})");
            }
        }
        if (_hub.Markets.Count > 0)
            sb.AppendLine($"Kalshi public markets visible: {_hub.Markets.Count} (prices are estimates of current executable prices).");
        else
            sb.AppendLine("Kalshi public markets: none retrieved yet (source may be unavailable).");
        return sb.ToString();
    }
}

/// <summary>
/// Guide Mode: deterministic answers grounded strictly in application data.
/// Educational answers are labeled as teaching content; data answers cite the actual numbers.
/// </summary>
public static class GuideMode
{
    public static string Answer(string question, DataHub hub, Database db)
    {
        var q = question.ToLowerInvariant();

        if (Contains(q, "injur", "out", "questionable", "hurt"))
        {
            var injuries = hub.Injuries.Take(8).ToList();
            if (injuries.Count == 0)
                return "I don't have any injury designations in my data yet. Injury reports refresh from ESPN's official reporting every few minutes while monitoring is on.";
            var lines = injuries.Select(i => $"- {i.PlayerName} ({i.TeamAbbr}, {i.Position}): {i.Status}" + (i.Confirmed ? " (official designation)" : " (reported, not yet an official designation)"));
            return "Here is the injury information I have right now:\n" + string.Join("\n", lines);
        }

        if (Contains(q, "schedule", "next game", "when do", "who plays"))
        {
            if (hub.Scoreboard.Count == 0) return "I don't have schedule data yet. Open the Schedule page and press refresh - it loads from ESPN's public API.";
            var next = hub.Scoreboard.Where(g => !g.IsFinished).Take(6);
            return "Upcoming games in my current data:\n" + string.Join("\n", next.Select(g => $"- {g.MatchupLabel}: {g.StartTimeUtc:u} ({g.Status})"));
        }

        if (Contains(q, "prediction", "pick", "opportunit", "value", "like this week"))
        {
            var preds = db.GetPredictions().Where(p => p.ParentId == 0).Take(5).ToList();
            if (preds.Count == 0)
                return "I haven't saved any predictions yet. Run a simulation in the Simulation Lab - I save every prediction with its data, seed and market price so results can be measured honestly later.";
            return "My saved predictions (latest first):\n" + string.Join("\n", preds.Select(p => $"- {p.Matchup} {p.Selection}: model {p.ModelProb:P0}, market {p.MarketPriceCents:F0}c, {p.Status}"));
        }

        if (Contains(q, "no bet", "why not", "don't you like"))
            return "When I say no bet, it means the model's estimated probability, the executable market price, fees and spread don't line up convincingly - or the data is too thin to trust. I'd rather wait than force a pick. That is a research judgment, never a guarantee.";

        if (Contains(q, "what does", "what is", "explain", "mean"))
        {
            if (Contains(q, "65", "%", "probability", "percent"))
                return "A probability like 65% means: if this situation were replayed many times, the model expects the outcome about 65 times out of 100. It is an estimate from the simulation - not a promise about any single game.";
            if (Contains(q, "edge"))
                return "An edge is the gap between what the model estimates and what a market price implies. If the model says 60% and the price implies 45%, the model sees about 15 points of estimated edge. Edges are estimates and can be wrong.";
            if (Contains(q, "ev", "expected value"))
                return "Expected value (EV) is the average result of a decision if it were repeated many times, after costs like fees. A positive EV means the price is better than the estimated probability suggests - on average, not every time.";
            if (Contains(q, "yes", "contract", "kalshi"))
                return "On Kalshi, a YES contract pays $1 if the event happens and $0 if it doesn't. Its price in cents roughly equals the market's implied probability (a 62c price implies about a 62% chance). Kalshi charges a trading fee; Tucker estimates it in every comparison.";
            if (Contains(q, "simulation", "monte carlo"))
                return "A Monte Carlo simulation replays the game thousands of times with slightly different random conditions each time, based on team ratings, injuries and usage. The share of replays where something happens is its estimated probability. More trials reduce sampling noise but cannot fix model error.";
            if (Contains(q, "changed", "why did"))
            {
                var preds = db.GetPredictions().Where(p => p.ParentId != 0).Take(3).ToList();
                if (preds.Count == 0) return "I haven't recorded any prediction updates yet. When injury news or new data arrives and I rerun a simulation, I save the new version with the reason so you can compare how my thinking changed.";
                return "Recent prediction updates:\n" + string.Join("\n", preds.Select(p => $"- {p.Matchup} {p.Selection}: {p.ModelProb:P0} ({p.ChangeReason})"));
            }
        }

        if (Contains(q, "bet", "wager", "money"))
            return "I never place bets and Tucker AI never submits orders. All wagering decisions are yours. Predictions are estimates, gambling involves financial risk, and you should never wager money you cannot afford to lose.";

        if (Contains(q, "help", "feature", "how do i", "where is"))
            return $"Quick tour: Home is the live command center. Schedule shows every week. Game Center opens from any game. Players has profiles and stats. Simulation Lab runs Monte Carlo. Kalshi Markets shows live public prices. Prediction History and Performance Center track accuracy over time. Current data status: {hub.HealthSummary()}";

        return $"I'm in Guide Mode right now (no local model detected), so I can only answer from the data inside the app. Right now I can see: {hub.Scoreboard.Count} games, {hub.Injuries.Count} injury notes, {hub.Markets.Count} Kalshi markets, and {db.GetPredictions().Count} saved predictions. You can also install Ollama and a model for full conversational answers - see Settings for instructions. What would you like to look at?";
    }

    public static string DescribeGame(Game game, SimResult? sim, DataHub hub)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{game.MatchupLabel} - {game.Status}" + (game.IsLive ? $" {game.Quarter} {game.Clock}" : $", kickoff {game.StartTimeUtc:u}"));
        if (!string.IsNullOrEmpty(game.Weather)) sb.AppendLine($"Weather: {game.Weather}");
        var injuries = game.Injuries.Where(i => i.Confirmed).Take(5).ToList();
        if (injuries.Count > 0)
            sb.AppendLine("Official injury designations: " + string.Join(", ", injuries.Select(i => $"{i.PlayerName} ({i.Status})")));
        if (sim != null)
        {
            sb.AppendLine($"Model estimate from {sim.Count:N0} simulations: {game.Home.Abbreviation} wins {sim.HomeWinProb:P0}, expected score {sim.ExpectedHome:F1}-{sim.ExpectedAway:F1}, total {sim.TotalMean:F1}.");
            sb.AppendLine("Assumptions: " + sim.Assumptions);
            sb.AppendLine("Remember: this is a statistical estimate, not a prediction of certainty.");
        }
        else
        {
            sb.AppendLine("No simulation has been run for this game yet - open the Simulation Lab and press Run.");
        }
        return sb.ToString();
    }

    private static bool Contains(string text, params string[] keys) => keys.Any(k => text.Contains(k, StringComparison.Ordinal));
}
