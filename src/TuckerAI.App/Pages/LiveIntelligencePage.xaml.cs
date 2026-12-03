using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class LiveIntelligencePage : Page
{
    public LiveIntelligencePage()
    {
        InitializeComponent();
        UpdateMonitorButton();
        Loaded += (_, _) => _ = ScanAsync();
    }

    private void UpdateMonitorButton()
        => MonitorButton.Content = Services.Hub.IsMonitoring ? "Pause monitoring" : "Resume monitoring";

    private void Monitor_Click(object sender, RoutedEventArgs e)
    {
        if (Services.Hub.IsMonitoring) Services.Hub.Stop();
        else Services.Hub.Start();
        UpdateMonitorButton();
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => _ = ScanAsync();

    private Task ScanAsync()
    {
        OpportunitiesList.ItemsSource = null;

        var live = Services.Hub.Scoreboard.Where(g => g.IsLive).ToList();
        LiveGamesText.Text = live.Count == 0
            ? "No games live right now. Live opportunity detection needs a game in progress, live box scores, and live market prices."
            : string.Join("\n", live.Select(g =>
                $"{g.MatchupLabel} - {g.HomeScore}-{g.AwayScore}, {g.Quarter} {g.Clock}. "
                + (Services.GetLatestSims(g.Id) is { } s ? $"Live projection updated {s.TimestampUtc.ToLocalTime():h:mm tt}." : "No simulation cached yet - open its Game Center to run one.")));

        var found = new List<OpportunityItem>();
        foreach (var g in live)
        {
            var sim = Services.GetLatestSims(g.Id);
            if (sim is null) continue;
            found.AddRange(OpportunityScanner.ScanGame(g, sim, Services.Hub.Markets, live: true));
            found.AddRange(OpportunityScanner.ScanPlayerProps(g, sim, Services.Hub.Markets, live: true));
        }

        var ranked = found.Where(f => f.Classification != "No Bet").OrderByDescending(f => f.EvPer100).ToList();
        OpportunitiesList.ItemsSource = ranked;

        if (ranked.Count > 0)
            Services.Notifier.OnOpportunity(ranked[0]);
        else if (live.Count > 0 && Services.Hub.Markets.Count > 0)
            Services.Notifier.OnNoBet("live scan");

        return Task.CompletedTask;
    }
}
