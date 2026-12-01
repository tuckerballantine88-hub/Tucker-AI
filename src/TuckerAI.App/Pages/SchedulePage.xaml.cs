using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class SchedulePage : Page
{
    private int _week;
    private int _seasonType = 2;

    public SchedulePage()
    {
        InitializeComponent();
        var items = new List<string>();
        for (int w = 1; w <= 18; w++) items.Add($"Week {w}");
        items.Add("Wild Card Round");
        items.Add("Divisional Round");
        items.Add("Conference Championship");
        items.Add("Super Bowl");
        WeekCombo.ItemsSource = items;
        WeekCombo.SelectedIndex = Math.Clamp(Services.Hub.CurrentWeek, 1, 18) - 1;
        _week = Services.Hub.CurrentWeek;
        Loaded += (_, _) => _ = LoadAsync();
    }

    private void Week_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var idx = WeekCombo.SelectedIndex;
        if (idx < 0) return;
        if (idx < 18)
        {
            _week = idx + 1;
            _seasonType = 2;
        }
        else
        {
            _week = idx - 17;   // 1..4
            _seasonType = 3;
        }
    }

    private void Load_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();

    private async Task LoadAsync()
    {
        LoadButton.IsEnabled = false;
        try
        {
            if (!Services.Hub.WeekSchedule.TryGetValue(_week, out var games) || games.Count == 0)
            {
                SourceText.Text = $"Loading week {_week} from ESPN's public API...";
                await Services.Hub.RefreshScheduleAsync(_week, _seasonType).ConfigureAwait(true);
            }

            games = Services.Hub.WeekSchedule.TryGetValue(_week, out var g2) ? g2 : new List<Game>();
            GamesList.ItemsSource = games.OrderBy(x => x.StartTimeUtc).ToList();
            SourceText.Text = games.Count == 0
                ? $"No games returned for week {_week}. Check the status bar - the schedule source may be unavailable."
                : $"Week {_week} - {games.Count} games. Source: ESPN public API. Loaded {DateTime.Now:h:mm tt}.";
        }
        catch (Exception ex)
        {
            SourceText.Text = $"Schedule source failed: {ex.Message}. Tucker will not show placeholder games - try again later.";
        }
        finally
        {
            LoadButton.IsEnabled = true;
        }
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
