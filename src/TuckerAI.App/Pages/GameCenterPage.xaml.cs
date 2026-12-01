using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System.Text;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class GameCenterPage : Page
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private Game? _game;
    private SimResult? _lastSim;
    private double _askMarketPriceCents;

    public GameCenterPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string id && id.Length > 0) LoadGame(id);
        else if (Services.Hub.Scoreboard.Count > 0) LoadGame(Services.Hub.Scoreboard.First().Id);
    }

    public void LoadGame(string gameId)
    {
        _game = Services.Hub.FindGame(gameId);
        if (_game is null)
        {
            MatchupText.Text = "Game not found in current data";
            GameMetaText.Text = "Open a game from Home or Schedule - the Game Center loads live from the app's data.";
            ScoreText.Text = "";
            return;
        }

        var g = _game;
        MatchupText.Text = g.MatchupLabel;
        GameMetaText.Text = $"{g.HomeTeamLine} vs {g.AwayTeamLine} - {g.KickoffLine}"
            + (string.IsNullOrEmpty(g.Weather) ? "" : $" - Weather: {g.Weather}");
        VenueText.Text = string.IsNullOrEmpty(g.Venue) ? "" : g.Venue;
        ScoreText.Text = g.ScoreLine;

        var injuries = g.Injuries.ToList();
        InjuriesText.Text = injuries.Count == 0
            ? "No injury designations recorded for this game yet. Reports refresh from official injury reporting every few minutes."
            : string.Join("\n", injuries.Select(i => $"{i.PlayerName} ({i.TeamAbbr} {i.Position}): {i.Status}"
                + (i.Confirmed ? " - official designation" : " - reported, not yet an official designation")));

        var homeRating = Services.Hub.Ratings.GetValueOrDefault(g.Home.Abbreviation);
        var awayRating = Services.Hub.Ratings.GetValueOrDefault(g.Away.Abbreviation);
        ComparisonText.Text = homeRating is null || awayRating is null
            ? "nflverse historical ratings still loading..."
            : $"{g.Home.Abbreviation}: scores {homeRating.OffPts:F1}, allows {homeRating.DefPts:F1} (last {homeRating.GamesUsed} games - {homeRating.SampleNote})\n" +
              $"{g.Away.Abbreviation}: scores {awayRating.OffPts:F1}, allows {awayRating.DefPts:F1} (last {awayRating.GamesUsed} games - {awayRating.SampleNote})\n" +
              "Model estimate: home field advantage 1.5 pts. Ratings never peek at future games.";

        MarketsText.Text = BuildMarketsText(g);

        _lastSim = Services.GetLatestSims(g.Id) ?? Services.Db.GetLatestSim(g.Id, "Pregame baseline");
        if (_lastSim is not null) RenderSim(_lastSim);
    }

    private string BuildMarketsText(Game g)
    {
        var markets = Services.Hub.Markets.Where(m => KalshiClient.TickerMentionsGame(m.Ticker, g)).ToList();
        if (markets.Count == 0)
        {
            var health = Services.Hub.Sources["Kalshi markets"];
            return health.Health == "OK"
                ? "No Kalshi markets currently matched to this game. Player-prop matching uses team and title heuristics and may miss some markets."
                : $"Kalshi public markets unavailable right now ({health.StatusText}). No prices are shown rather than stale ones.";
        }

        var sb = new StringBuilder();
        foreach (var m in markets.Take(8))
        {
            var ask = double.TryParse(m.YesAsk, out var a) ? a : 0;
            sb.AppendLine($"{m.Title}");
            sb.AppendLine($"   YES bid/ask: {m.YesBid}/{m.YesAsk}c - spread {m.SpreadCents:F0}c - volume {m.VolumeLong:N0} - closes {m.CloseTimeUtc?.ToLocalTime():MMM d h:mm tt}");
            if (_lastSim is not null && ask > 0)
            {
                double modelProb = (m.Title?.Contains(g.Home.Abbreviation, StringComparison.OrdinalIgnoreCase) ?? false)
                    ? _lastSim.HomeWinProb : _lastSim.AwayWinProb;
                double edge = MarketMath.EdgeCents(modelProb, ask);
                sb.AppendLine($"   Model: {modelProb:P0} vs implied {MarketMath.ImpliedProb(ask):P0} - estimated edge {edge:F1} pts (estimate only; fees and spread included in EV check).");
            }
        }
        return sb.ToString();
    }

    private async void RunSim_Click(object sender, RoutedEventArgs e)
    {
        if (_game is null) return;
        RunSimButton.IsEnabled = false;
        SimProgress.Visibility = Visibility.Visible;
        SimResultsText.Text = "Building model inputs from live data (ratings, rosters, usage)...";

        try
        {
            var game = _game;
            int count = _simCount;
            if (Services.Hub.Ratings.Count == 0)
                await Services.Hub.RefreshRatingsAsync().ConfigureAwait(true);

            var input = await Services.BuildBaselineInputAsync(game, count, Random.Shared.NextInt64()).ConfigureAwait(true);

            if (input.HomePlayers.Count == 0 && input.AwayPlayers.Count == 0)
                SimResultsText.Text += "\nNote: player usage data is limited right now - team-level simulation only. Player projections will be honest about missing data.";

            var progress = new Progress<double>(p => _dispatcher.TryEnqueue(() => SimProgress.Value = p));
            var result = await Task.Run(() => Services.Engine.Run(input, p => ((IProgress<double>)progress).Report(p))).ConfigureAwait(true);

            _lastSim = result;
            Services.LockLatestSims(game.Id, result);
            Services.Db.SaveSimResult(result);
            RenderSim(result);
            Services.Notifier.OnSimulationCompleted(result, previous: null);
        }
        catch (Exception ex)
        {
            SimResultsText.Text = $"Simulation failed: {ex.Message}";
        }
        finally
        {
            RunSimButton.IsEnabled = true;
            SimProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderSim(SimResult sim)
    {
        SimResultsText.Text =
            $"{sim.Matchup} - {sim.ScenarioLabel}\n" +
            $"Home win: {sim.HomeWinProb:P0}   |   Away win: {sim.AwayWinProb:P0}\n" +
            $"Expected score: {sim.ExpectedHome:F1} - {sim.ExpectedAway:F1} (median {sim.MedianHome:F0}-{sim.MedianAway:F0})\n" +
            $"Total: {sim.TotalMean:F1}   |   P(home by 3+): {sim.HomeCoverMinus3Prob:P0}   |   P(total over 44.5): {sim.TotalOver44Prob:P0}\n\n" +
            sim.Assumptions;

        SimDiagnosticsText.Text =
            $"Diagnostics: {sim.Count:N0} trials, seed {sim.Seed} (reproducible), completed in {sim.DurationMs:N0} ms, model {sim.ModelVersion}. " +
            "Sampling uncertainty narrows with more trials, but model uncertainty - the quality of inputs - is what truly limits accuracy.";

        PlayerList.ItemsSource = sim.Players
            .Where(p => p.Histograms.Count > 0)
            .OrderByDescending(p => p.Stats("RecYds").Item1 > 8 ? 1 : 0)
            .ThenBy(p => p.Name).ToList();

        SavePredictionButton.Visibility = Visibility.Visible;
        MarketsText.Text = _game is null ? MarketsText.Text : BuildMarketsText(_game);
    }

    private void SavePrediction_Click(object sender, RoutedEventArgs e)
    {
        if (_lastSim is null || _game is null) return;
        var ask = Services.Hub.Markets
            .Where(m => KalshiClient.TickerMentionsGame(m.Ticker, _game))
            .Select(m => double.TryParse(m.YesAsk, out var a) ? a : 0)
            .Where(a => a > 0).OrderBy(a => a).FirstOrDefault();

        var pred = new Prediction
        {
            CreatedUtc = DateTime.UtcNow,
            GameId = _game.Id,
            Matchup = _game.MatchupLabel,
            Market = "Moneyline",
            Selection = $"{_game.Home.Abbreviation} wins (YES)",
            ModelProb = _lastSim.HomeWinProb,
            MarketPriceCents = ask,
            SimCount = _lastSim.Count,
            Seed = _lastSim.Seed,
            ModelVersion = _lastSim.ModelVersion,
            DataSources = "ESPN public API, nflverse games.csv",
            Assumptions = _lastSim.Assumptions,
            Reason = "Pregame simulation saved before kickoff. Never rewritten after results are known.",
            EdgeCents = ask > 0 ? MarketMath.EdgeCents(_lastSim.HomeWinProb, ask) : 0,
            EvPer100 = ask > 0 ? MarketMath.EvYesCents(_lastSim.HomeWinProb, ask) : 0
        };
        Services.Db.SavePrediction(pred);
        Services.Sounds.Play("ui_confirm");
        SavePredictionButton.Content = "Prediction saved to history";
        SavePredictionButton.IsEnabled = false;
    }

    private async void AskTucker_Click(object sender, RoutedEventArgs e)
    {
        if (_game is null) return;
        AskTuckerButton.IsEnabled = false;
        AnalysisText.Text = "Tucker is reviewing this game...";
        try
        {
            var answer = await Services.Brain.AnalyzeGameAsync(_game, _lastSim).ConfigureAwait(false);
            _dispatcher.TryEnqueue(() => AnalysisText.Text = answer);
        }
        catch (Exception ex)
        {
            _dispatcher.TryEnqueue(() => AnalysisText.Text = $"Tucker couldn't finish the analysis: {ex.Message}");
        }
        finally
        {
            _dispatcher.TryEnqueue(() => AskTuckerButton.IsEnabled = true);
        }
    }

    private int _simCount = 25000;
    private void Count_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _simCount = new[] { 10000, 25000, 50000, 100000, 250000, 500000, 1000000 }[Math.Max(0, CountCombo.SelectedIndex)];

    // Auto-settle predictions for this game when it finishes (honest record keeping).
    private void SettleIfFinished()
    {
        if (_game?.IsFinished != true) return;
        var homeWon = _game.HomeScore > _game.AwayScore;
        foreach (var p in Services.Db.GetPredictions().Where(p => p.GameId == _game.Id && p.Status == PredictionStatus.Open))
        {
            bool correct = p.Selection.Contains(_game.Home.Abbreviation, StringComparison.OrdinalIgnoreCase) ? homeWon : !homeWon;
            Services.Db.SettlePrediction(p.Id, correct);
        }
    }
}
