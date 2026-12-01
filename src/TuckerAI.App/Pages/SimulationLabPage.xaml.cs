using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class SimulationLabPage : Page
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private Game? _game;
    private SimResult? _last;
    private int _count = 25000;

    public SimulationLabPage()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadGames();
    }

    private void LoadGames()
    {
        var games = Services.Hub.Scoreboard.Where(g => !g.IsFinished)
            .Concat(Services.Hub.WeekSchedule.Values.SelectMany(v => v).Where(g => !g.IsFinished))
            .GroupBy(g => g.Id).Select(g => g.First())
            .OrderBy(g => g.StartTimeUtc).ToList();
        GameCombo.ItemsSource = games.Select(g => $"{g.MatchupLabel} - {g.KickoffLine}").ToList();
        _games = games;
        if (games.Count > 0) GameCombo.SelectedIndex = 0;
        else ResultsText.Text = "No upcoming games in the data yet. Load the schedule first, then come back.";
    }

    private List<Game> _games = new();

    private void Game_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var idx = GameCombo.SelectedIndex;
        _game = (idx >= 0 && idx < _games.Count) ? _games[idx] : null;
    }

    private void Count_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => _count = new[] { 10000, 25000, 50000, 100000, 250000, 500000, 1000000 }[Math.Max(0, CountCombo.SelectedIndex)];

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_game is null) return;
        RunButton.IsEnabled = false;
        SimProgress.Visibility = Visibility.Visible;
        ResultsText.Text = "Building inputs (team ratings, rosters, usage, injuries, weather)...";

        try
        {
            var game = _game;
            if (Services.Hub.Ratings.Count == 0)
                await Services.Hub.RefreshRatingsAsync().ConfigureAwait(true);

            var input = await Services.BuildBaselineInputAsync(game, _count, Random.Shared.NextInt64()).ConfigureAwait(true);
            var progress = new Progress<double>(p => _dispatcher.TryEnqueue(() => SimProgress.Value = p));
            var result = await Task.Run(() => Services.Engine.Run(input, p => ((IProgress<double>)progress).Report(p))).ConfigureAwait(true);

            _last = result;
            Services.LockLatestSims(game.Id, result);
            Services.Db.SaveSimResult(result);
            Render(result);
            Services.Notifier.OnSimulationCompleted(result, null);
        }
        catch (Exception ex)
        {
            ResultsText.Text = $"Simulation failed: {ex.Message}";
        }
        finally
        {
            RunButton.IsEnabled = true;
            SimProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void Render(SimResult sim)
    {
        ResultsText.Text =
            $"{sim.Matchup} ({sim.Count:N0} trials)\n" +
            $"Home team win: {sim.HomeWinProb:P0}  |  away win: {sim.AwayWinProb:P0}\n" +
            $"Expected score: {sim.ExpectedHome:F1} - {sim.ExpectedAway:F1} (median {sim.MedianHome:F0}-{sim.MedianAway:F0})\n" +
            $"Total: {sim.TotalMean:F1}  |  P(home by 3+): {sim.HomeCoverMinus3Prob:P0}  |  P(over 44.5): {sim.TotalOver44Prob:P0}\n\n" +
            sim.Assumptions;

        DiagnosticsText.Text =
            $"Seed {sim.Seed} (reproducible) · {sim.Count:N0} trials · {sim.DurationMs:N0} ms · model {sim.ModelVersion} · data timestamp {sim.TimestampUtc.ToLocalTime():u} · " +
            "confidence intervals: a 60% estimate from 25k trials has roughly a ±0.6% sampling interval - but the model's real-world uncertainty is larger than that, and Tucker never treats the sampling interval as certainty.";

        PlayerList.ItemsSource = sim.Players.Where(p => p.Histograms.Count > 0).OrderBy(p => p.Name).ToList();
        SaveButton.Visibility = Visibility.Visible;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_last is null || _game is null) return;
        var ask = Services.Hub.Markets
            .Where(m => KalshiClient.TickerMentionsGame(m.Ticker, _game))
            .Select(m => double.TryParse(m.YesAsk, out var a) ? a : 0)
            .Where(a => a > 0).OrderBy(a => a).FirstOrDefault();

        Services.Db.SavePrediction(new Prediction
        {
            CreatedUtc = DateTime.UtcNow,
            GameId = _game.Id,
            Matchup = _game.MatchupLabel,
            Market = "Moneyline",
            Selection = $"{_game.Home.Abbreviation} wins (YES)",
            ModelProb = _last.HomeWinProb,
            MarketPriceCents = ask,
            SimCount = _last.Count,
            Seed = _last.Seed,
            ModelVersion = _last.ModelVersion,
            DataSources = "ESPN public API, nflverse games.csv",
            Assumptions = _last.Assumptions,
            Reason = "Pregame simulation saved before kickoff.",
            EdgeCents = ask > 0 ? MarketMath.EdgeCents(_last.HomeWinProb, ask) : 0,
            EvPer100 = ask > 0 ? MarketMath.EvYesCents(_last.HomeWinProb, ask) : 0
        });
        Services.Sounds.Play("ui_confirm");
        SaveButton.Content = "Saved - never rewritten later";
        SaveButton.IsEnabled = false;
    }
}
