using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class HomePage : Page
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

    public HomePage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
        Services.Hub.ScoreboardChanged += OnHubChanged;
        Services.Hub.NewsChanged += OnHubChanged;
        Unloaded += (_, _) =>
        {
            Services.Hub.ScoreboardChanged -= OnHubChanged;
            Services.Hub.NewsChanged -= OnHubChanged;
        };
    }

    private void OnHubChanged() => _dispatcher.TryEnqueue(() => _ = LoadAsync());

    private async Task LoadAsync()
    {
        try
        {
            await LoadCoreAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // A data hiccup must never take the command centre down.
            Services.Log("HomePage: refresh failed: " + ex);
            TopPicksText.Text = "Tucker could not refresh the command centre just now. Monitoring retries automatically.";
        }
    }

    private async Task LoadCoreAsync()
    {
        var games = Services.Hub.Scoreboard;
        if (games.Count == 0)
        {
            HeadlinePickText.Text = "Loading tonight's games...";
            HeadlineWhyText.Text = Services.Hub.Sources["ESPN scoreboard"].StatusText;
            DataStatusText.Text = Services.Hub.HealthSummary();
            GamesList.ItemsSource = null;
            TopPicksText.Text = "Waiting for the schedule before comparing games.";
        }
        else
        {
            ApplyFilter(games);
        }

        // Everything that needs no simulation is drawn first, so the dashboard
        // appears straight away and only the pick fills in behind it.
        var injuries = Services.Hub.Injuries.Take(6).ToList();
        InjuriesText.Text = injuries.Count == 0
            ? "No injury designations in the data yet - reports refresh every few minutes while monitoring is on."
            : string.Join("\n", injuries.Select(i => $"{i.PlayerName} ({i.TeamAbbr} {i.Position}): {i.Status}" + (i.Confirmed ? "" : " - reported, not yet official")));

        var news = Services.Hub.News.Take(4).ToList();
        NewsText.Text = news.Count == 0
            ? Services.Hub.Sources["News feeds"].StatusText
            : string.Join("\n\n", news.Select(n => $"{n.Title}\n{n.Source} - {n.PublishedUtc.ToLocalTime():MMM d HH:mm}"));

        DataStatusText.Text = Services.Hub.HealthSummary();
        var last = Services.Hub.LastFullRefreshUtc;
        LastRefreshText.Text = "Last scoreboard refresh: " + (last == default
            ? "not yet"
            : $"{(DateTime.UtcNow - last).TotalMinutes:F0} minutes ago");

        RecordText.Text = BuildRecord();

        // Now give the nearest games a real forecast (this takes a few seconds the
        // first time, because ratings and rosters are downloaded).
        if (games.Count > 0)
            HeadlineWhyText.Text = "Tucker is pulling ratings, rosters and injuries, then simulating every game...";

        await Services.EnsureSimsAsync(4, 6000).ConfigureAwait(true);

        var best = Services.BestSelection(out var bestGame);
        if (best is not null && bestGame is not null)
        {
            bool homeStronger = best.HomeWinProb >= 0.5;
            double confidence = homeStronger ? best.HomeWinProb : best.AwayWinProb;
            string winner = homeStronger ? bestGame.Home.Abbreviation : bestGame.Away.Abbreviation;
            string opponent = homeStronger ? bestGame.Away.Abbreviation : bestGame.Home.Abbreviation;

            HeadlinePickText.Text = $"{winner} to beat {opponent}  -  {confidence:P0} confidence";
            HeadlineWhyText.Text =
                $"Tucker ran {best.Count:N0} simulations of {bestGame.MatchupLabel}. " +
                $"The model expects {bestGame.Away.Abbreviation} {best.ExpectedAway:F0} - {bestGame.Home.Abbreviation} {best.ExpectedHome:F0} " +
                $"for a total near {best.TotalMean:F0} points. " +
                (Services.Hub.Injuries.Count > 0
                    ? $"Injury designations are already priced in ({Services.Hub.Injuries.Count} in the data). "
                    : "No injury designations are in the data yet. ") +
                "This is a statistical estimate, not a guarantee.";
            HeadlineScoreText.Text = $"Seed {best.Seed} (reproducible) - model {best.ModelVersion} - pick confidence {confidence:P0}";
        }
        else if (games.Count > 0)
        {
            HeadlinePickText.Text = "No forecast available yet";
            HeadlineWhyText.Text = "Tucker needs scores, ratings and a roster before it will forecast a game. It will retry on its own.";
            HeadlineScoreText.Text = Services.Hub.HealthSummary();
        }

        await UpdateTopPicksAsync().ConfigureAwait(true);
    }

    /// <summary>Tucker's record, with the sample size next to every percentage.</summary>
    private static string BuildRecord()
    {
        var settled = Services.Db.GetPredictions().Where(p => p.Status == PredictionStatus.Settled).ToList();
        if (settled.Count == 0)
            return "No settled predictions yet. Tucker saves a forecast for every upcoming game and settles it when the game ends.";

        int hits = settled.Count(p => p.Outcome == 1);
        var (lo, hi) = Distributions.WilsonInterval(hits, settled.Count);
        var bands = settled
            .GroupBy(p => p.ModelProb switch { < 0.55 => "Under 55%", < 0.65 => "55-65%", < 0.75 => "65-75%", _ => "75%+" })
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Key}: {g.Count(p => p.Outcome == 1)}/{g.Count()} ({(double)g.Count(p => p.Outcome == 1) / g.Count():P0})");
        return $"{hits}/{settled.Count} correct ({(double)hits / settled.Count:P1}, 95% CI {lo:P0}-{hi:P0})\n" +
               string.Join("  |  ", bands);
    }

    private async Task UpdateTopPicksAsync()
    {
        try
        {
            var candidates = new List<OpportunityItem>();
            foreach (var game in Services.Hub.Scoreboard.Where(g => !g.IsFinished).Take(8))
            {
                var sim = Services.GetLatestSims(game.Id);
                if (sim is null) continue;
                candidates.AddRange(OpportunityScanner.ScanGame(game, sim, Services.Hub.Markets, live: game.IsLive));
                candidates.AddRange(OpportunityScanner.ScanPlayerProps(game, sim, Services.Hub.Markets, live: game.IsLive));
            }

            var picks = OpportunityScanner.Rank(candidates);
            if (picks.Count > 0)
            {
                TopPicksText.Text = string.Join("\n\n", picks.Take(3).Select(p =>
                    $"{p.Classification}: {p.Selection} ({p.Game})\nModel {p.ModelProb:P0} vs market {p.MarketImpliedProb:P0} - est. edge {p.EdgeCents:F1} pts"));
            }
            else if (Services.Hub.Markets.Count > 0)
            {
                TopPicksText.Text = "Market prices are loaded, but after fees, spread and liquidity nothing qualifies as a convincing opportunity. Tucker would rather wait than force a pick.";
            }
            else
            {
                // No market data available: still show the model's own confidence,
                // clearly labelled as a forecast without a price comparison.
                var best = Services.BestSelection(out var bestGame);
                TopPicksText.Text = best is not null && bestGame is not null
                    ? $"Market prices unavailable right now, so this is the model alone:\n" +
                      $"{bestGame.MatchupLabel} - {(best.HomeWinProb >= 0.5 ? bestGame.Home.Abbreviation : bestGame.Away.Abbreviation)} " +
                      $"{Math.Max(best.HomeWinProb, best.AwayWinProb):P0} confidence ({best.Count:N0} simulations)"
                    : Services.Hub.Sources["Kalshi markets"].StatusText;
            }
        }
        catch (Exception ex)
        {
            TopPicksText.Text = $"Scan unavailable: {ex.Message}";
        }
        await Task.CompletedTask;
    }

    private void ApplyFilter(List<Game> games)
    {
        var idx = FilterCombo.SelectedIndex;
        var filtered = idx switch
        {
            1 => games.Where(g => g.IsLive),
            2 => games.Where(g => g.Status == GameStatus.Scheduled),
            3 => games.Where(g => g.IsFinished),
            _ => games
        };
        GamesList.ItemsSource = filtered.OrderBy(g => g.StartTimeUtc).ToList();
    }

    private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => ApplyFilter(Services.Hub.Scoreboard);

    private void GamesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GamesList.SelectedItem is Game g)
        {
            GamesList.SelectedItem = null;
            Services.Main.NavigateToGameCenter(g.Id);
        }
    }

    private void OpenPicks_Click(object sender, RoutedEventArgs e) => Services.Main.Navigate("picks");
    private void OpenPerformance_Click(object sender, RoutedEventArgs e) => Services.Main.Navigate("performance");

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        Services.Sounds.Play("ui_select");
        _ = Services.Hub.RefreshScoreboardAsync();
        _ = Services.Hub.RefreshMarketsAsync();
        _ = Task.Run(async () => await Services.EnsureSimsAsync().ConfigureAwait(false));
    }
}
