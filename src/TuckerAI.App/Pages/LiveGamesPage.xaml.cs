using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class LiveGamesPage : Page
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

    public LiveGamesPage()
    {
        InitializeComponent();
        Loaded += (_, _) => _ = LoadAsync();
        Services.Hub.ScoreboardChanged += OnHubChanged;
        Unloaded += (_, _) => Services.Hub.ScoreboardChanged -= OnHubChanged;
    }

    private void OnHubChanged() => _dispatcher.TryEnqueue(() => _ = LoadAsync());

    private async Task LoadAsync()
    {
        try
        {
            var live = Services.Hub.Scoreboard.Where(g => g.IsLive).ToList();
            var upcoming = Services.Hub.Scoreboard
                .Where(g => g.Status == GameStatus.Scheduled && (g.StartTimeUtc - DateTime.UtcNow).TotalHours < 10).ToList();
            var recent = Services.Hub.Scoreboard.Where(g => g.IsFinished).Take(4).ToList();

            GamesList.ItemsSource = live.Concat(upcoming).Concat(recent).ToList();

            // Give the watched games a real forecast, so each row has a read.
            await Services.EnsureSimsAsync(8).ConfigureAwait(true);

            var reads = new List<string>();
            foreach (var g in live.Concat(upcoming).Take(5))
            {
                var sim = Services.GetLatestSims(g.Id);
                reads.Add(sim is null ? $"{g.MatchupLabel}: no forecast yet" : Explain.Short(g, sim));
            }

            LiveSummaryText.Text =
                (live.Count == 0
                    ? "No games are live right now. When one starts, Tucker updates its projection from the live score and clock."
                    : $"{live.Count} game(s) live. Tucker refreshes scores every minute and re-forecasts when an injury changes a projection.")
                + (reads.Count > 0 ? "\n\n" + string.Join("\n", reads) : "");

            var health = Services.Hub.Sources["ESPN scoreboard"];
            if (health.Health != "OK")
                LiveSummaryText.Text += $"\nScore source status: {health.StatusText}";
        }
        catch (Exception ex)
        {
            Services.Log("LiveGamesPage: load failed: " + ex);
            LiveSummaryText.Text = "Tucker could not refresh the live games just now - it will retry automatically.";
        }
    }

    private void OpenGame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string id)
            Services.Main.NavigateToGameCenter(id);
    }

    private void GamesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GamesList.SelectedItem is Game g)
        {
            GamesList.SelectedItem = null;
            Services.Main.NavigateToGameCenter(g.Id);
        }
    }
}
