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

    private Task LoadAsync()
    {
        var live = Services.Hub.Scoreboard.Where(g => g.IsLive).ToList();
        var upcoming = Services.Hub.Scoreboard.Where(g => g.Status == GameStatus.Scheduled && (g.StartTimeUtc - DateTime.UtcNow).TotalHours < 10).ToList();
        var recent = Services.Hub.Scoreboard.Where(g => g.IsFinished).Take(4).ToList();

        GamesList.ItemsSource = live.Concat(upcoming).Concat(recent).ToList();

        LiveSummaryText.Text = live.Count == 0
            ? "No games are live right now. When a game starts, Tucker updates projections from the actual score, clock and box score - and re-evaluates live markets."
            : $"{live.Count} game(s) live. Tucker refreshes live scores every minute and reruns simulations when injuries or developments change a projection.";

        if (Services.Hub.Sources["ESPN scoreboard"].Health != "OK")
            LiveSummaryText.Text += $"\nScore source status: {Services.Hub.Sources["ESPN scoreboard"].StatusText}";

        return Task.CompletedTask;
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
