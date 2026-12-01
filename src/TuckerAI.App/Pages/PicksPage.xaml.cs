using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class PicksPage : Page
{
    public PicksPage()
    {
        InitializeComponent();
        Loaded += (_, _) => _ = ScanAsync();
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => _ = ScanAsync();

    private async Task ScanAsync()
    {
        SummaryText.Text = "Scanning upcoming games against available Kalshi markets...";
        PicksList.ItemsSource = null;

        try
        {
            var candidates = new List<OpportunityItem>();
            var games = Services.Hub.Scoreboard.Where(g => !g.IsFinished).ToList();

            foreach (var g in games)
            {
                var sim = Services.GetLatestSims(g.Id);
                if (sim is null) continue;
                candidates.AddRange(OpportunityScanner.ScanGame(g, sim, Services.Hub.Markets, live: g.IsLive));
                candidates.AddRange(OpportunityScanner.ScanPlayerProps(g, sim, Services.Hub.Markets, live: g.IsLive));
            }

            var picks = OpportunityScanner.Rank(candidates);
            PicksList.ItemsSource = picks;

            if (picks.Count == 0)
            {
                if (Services.Hub.Markets.Count == 0)
                    SummaryText.Text = "No Kalshi markets are available right now, so no comparisons can be made. Tucker will not invent prices. (Source status: " + Services.Hub.Sources["Kalshi markets"].StatusText + ")";
                else if (games.All(g => Services.GetLatestSims(g.Id) is null))
                    SummaryText.Text = "No simulations have been run yet. Open the Simulation Lab and run one for each game you care about - Tucker then compares every cached simulation against live prices.";
                else
                    SummaryText.Text = "Scan complete: after fees, spread and liquidity requirements, nothing qualifies as a convincing opportunity right now. I'd rather wait than force a pick.";
            }
            else
            {
                SummaryText.Text = $"{picks.Count} candidate(s) found across {games.Count} upcoming games. Research classifications only - never guarantees, and Tucker never places orders.";
            }
        }
        catch (Exception ex)
        {
            SummaryText.Text = $"Scan failed: {ex.Message}";
        }
        await Task.CompletedTask;
    }
}
