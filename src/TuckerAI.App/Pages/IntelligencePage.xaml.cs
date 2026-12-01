using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class IntelligencePage : Page
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

    public IntelligencePage()
    {
        InitializeComponent();
        Loaded += (_, _) => _ = LoadAsync();
        Services.Hub.NewsChanged += OnChanged;
        Unloaded += (_, _) => Services.Hub.NewsChanged -= OnChanged;
    }

    private void OnChanged() => _dispatcher.TryEnqueue(() => _ = LoadAsync());

    private Task LoadAsync()
    {
        var news = Services.Hub.News;
        var idx = FilterCombo.SelectedIndex;
        if (idx == 1) news = news.Where(n => n.Category == "Injury").ToList();
        else if (idx == 2) news = news.Where(n => n.Category == "Lineup").ToList();
        else if (idx == 3) news = news.Where(n => n.Category == "Market").ToList();
        NewsList.ItemsSource = news.OrderByDescending(n => n.Importance).ThenByDescending(n => n.PublishedUtc).ToList();

        var injuries = Services.Hub.Injuries.ToList();
        InjuriesText.Text = injuries.Count == 0
            ? "No injury designations in the data yet. Practice-participation and game-day designations are monitored around the clock while the app is open."
            : string.Join("\n\n", injuries.GroupBy(i => i.TeamAbbr).Take(10).Select(t =>
                $"{t.Key}: " + string.Join("; ", t.Select(i => $"{i.PlayerName} ({i.Position}) {i.Status}" + (i.Confirmed ? "" : " [reported, unconfirmed]")))));

        if (Services.Hub.Sources["News feeds"].Health != "OK")
            InjuriesText.Text += $"\n\nNews source status: {Services.Hub.Sources["News feeds"].StatusText}";

        return Task.CompletedTask;
    }

    private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e) => _ = LoadAsync();

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _ = Services.Hub.RefreshNewsAsync();
        _ = Services.Hub.RefreshInjuriesAsync();
        Services.Sounds.Play("ui_select");
    }
}
