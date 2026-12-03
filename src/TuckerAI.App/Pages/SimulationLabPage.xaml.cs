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
    private List<Game> _games = new();

    public SimulationLabPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadGamesAsync();
    }

    private async Task LoadGamesAsync()
    {
        try
        {
            var games = Services.Hub.Scoreboard.Where(g => !g.IsFinished)
                .Concat(Services.Hub.WeekSchedule.Values.SelectMany(v => v).Where(g => !g.IsFinished))
                .GroupBy(g => g.Id).Select(g => g.First())
                .OrderBy(g => g.StartTimeUtc).ToList();

            GameCombo.ItemsSource = games.Select(g => $"{g.MatchupLabel} - {g.KickoffLine}").ToList();
            _games = games;
            if (games.Count > 0)
            {
                GameCombo.SelectedIndex = 0;
                _game = games[0];
                ResultsText.Text = "Press Run simulation. Tucker will name a winner, a confidence level and explain why.";
            }
            else
            {
                ResultsText.Text = "No upcoming games in the data yet. Open Home and press Refresh, then come back here.";
            }
        }
        catch (Exception ex)
        {
            ResultsText.Text = $"Games could not be loaded: {ex.Message}";
        }
        await Task.CompletedTask;
    }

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
        ResultsText.Text = "Building inputs (ratings, rosters, usage, injuries, weather)...";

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

            // Every forecast is written to the prediction history automatically.
            Services.SaveForecast(game, result);
            SaveButton.Content = "Saved to history";

            Render(game, result);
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

    private void Render(Game game, SimResult sim)
    {
        ResultsText.Text = Explain.Pick(game, sim) + "\n\n" + Explain.Why(game, sim, game.Injuries.Count);
        DiagnosticsText.Text =
            $"Seed {sim.Seed} (reproducible) - {sim.Count:N0} trials - {sim.DurationMs:N0} ms - model {sim.ModelVersion}. " +
            "More trials narrow the sampling noise; the quality of the inputs is what really limits accuracy.";
        PlayerList.ItemsSource = sim.Players
            .Where(p => p.Histograms.Count > 0)
            .OrderByDescending(p => p.Stats("RecYds").mean is var r && !double.IsNaN(r) ? r : 0)
            .ThenBy(p => p.Name)
            .ToList();
        SaveButton.Visibility = Visibility.Visible;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_last is null || _game is null) return;
        Services.LockLatestSims(_game.Id, _last);
        Services.Db.SaveSimResult(_last);
        Services.Sounds.Play("ui_confirm");
        SaveButton.Content = "Saved to history";
    }
}
