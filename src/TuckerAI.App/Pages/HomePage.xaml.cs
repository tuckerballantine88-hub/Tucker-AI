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
        Loaded += (_, _) => _ = LoadAsync();
        Services.Hub.ScoreboardChanged += OnHubChanged;
        Services.Hub.NewsChanged += OnHubChanged;
        Unloaded += (_, _) => { Services.Hub.ScoreboardChanged -= OnHubChanged; Services.Hub.NewsChanged -= OnHubChanged; };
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
            TopPicksText.Text = Services.Hub.Sources["ESPN scoreboard"].StatusText;
            DataStatusText.Text = Services.Hub.HealthSummary();
            GamesList.ItemsSource = null;
        }
        else
        {
            ApplyFilter(games);
        }

        var injuries = Services.Hub.Injuries.Take(6).ToList();
        InjuriesText.Text = injuries.Count == 0
            ? "No injury designations in my data yet - reports refresh every few minutes while monitoring is on."
            : string.Join("\n", injuries.Select(i => $"{i.PlayerName} ({i.TeamAbbr} {i.Position}): {i.Status}" + (i.Confirmed ? "" : " - reported, not yet official")));

        var news = Services.Hub.News.Take(5).ToList();
        NewsText.Text = news.Count == 0
            ? Services.Hub.Sources["News feeds"].StatusText
            : string.Join("\n\n", news.Select(n => $"{n.Title}\n{n.Source} - {n.PublishedUtc.ToLocalTime():MMM d HH:mm}"));

        DataStatusText.Text = Services.Hub.HealthSummary();
        var last = Services.Hub.LastFullRefreshUtc;
        LastRefreshText.Text = "Last scoreboard refresh: " + (last == default
            ? "not yet"
            : $"{(DateTime.UtcNow - last).TotalMinutes:F0} minutes ago");

        await UpdateTopPicksAsync().ConfigureAwait(true);
    }

    private async Task UpdateTopPicksAsync()
    {
        try
        {
            var candidates = new List<OpportunityItem>();
            foreach (var game in Services.Hub.Scoreboard.Where(g => !g.IsFinished).Take(6))
            {
                var sim = Services.GetLatestSims(game.Id);
                if (sim is null) continue;
                candidates.AddRange(OpportunityScanner.ScanGame(game, sim, Services.Hub.Markets, live: game.IsLive));
            }
            var picks = OpportunityScanner.Rank(candidates);
            TopPicksText.Text = picks.Count == 0
                ? "No qualifying opportunities right now. Run simulations in the Simulation Lab so Tucker can compare model probabilities against live market prices."
                : string.Join("\n\n", picks.Take(3).Select(p => $"{p.Classification}: {p.Selection} ({p.Game})\nModel {p.ModelProb:P0} vs market {p.MarketImpliedProb:P0} - est. edge {p.EdgeCents:F1} pts"));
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

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _ = Services.Hub.RefreshScoreboardAsync();
        _ = Services.Hub.RefreshMarketsAsync();
        Services.Sounds.Play("ui_select");
    }
}
