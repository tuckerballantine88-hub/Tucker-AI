using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

/// <summary>
/// Tucker's Top Picks. Every upcoming game is forecast first, so this page has
/// real work to show even when Kalshi prices are unavailable. With prices it
/// compares model against market; without them it ranks the model's own
/// confidence and says plainly that no price comparison was made.
/// </summary>
public sealed partial class PicksPage : Page
{
    public PicksPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await ScanAsync();
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => _ = ScanAsync();

    private async Task ScanAsync()
    {
        SummaryText.Text = "Tucker is forecasting every upcoming game...";
        PicksList.ItemsSource = null;

        try
        {
            await Services.EnsureSimsAsync(8).ConfigureAwait(true);

            var games = Services.Hub.Scoreboard.Where(g => !g.IsFinished).ToList();
            var candidates = new List<OpportunityItem>();

            foreach (var g in games)
            {
                var sim = Services.GetLatestSims(g.Id);
                if (sim is null) continue;
                candidates.AddRange(OpportunityScanner.ScanGame(g, sim, Services.Hub.Markets, live: g.IsLive));
                candidates.AddRange(OpportunityScanner.ScanPlayerProps(g, sim, Services.Hub.Markets, live: g.IsLive));
            }

            var priced = OpportunityScanner.Rank(candidates);
            if (priced.Count > 0)
            {
                PicksList.ItemsSource = priced;
                SummaryText.Text = $"{priced.Count} priced opportunity(s) across {games.Count} upcoming games. " +
                                   "Research classifications only - Tucker never places orders or executes trades.";
                return;
            }

            // No usable market prices: rank the model's own confidence instead and
            // be explicit that no price comparison was made.
            var modelOnly = games
                .Select(g => (game: g, sim: Services.GetLatestSims(g.Id)))
                .Where(x => x.sim is not null)
                .Select(x =>
                {
                    var sim = x.sim!;
                    var game = x.game;
                    bool home = sim.HomeWinProb >= 0.5;
                    double confidence = home ? sim.HomeWinProb : sim.AwayWinProb;
                    return new OpportunityItem
                    {
                        Game = game.MatchupLabel,
                        Market = "Model forecast (no market price)",
                        Selection = $"{(home ? game.Home.Abbreviation : game.Away.Abbreviation)} to beat " +
                                    $"{(home ? game.Away.Abbreviation : game.Home.Abbreviation)}",
                        ModelProb = confidence,
                        MarketImpliedProb = 0,
                        EdgeCents = 0,
                        EvPer100 = 0,
                        Classification = Explain.ConfidenceLabel(confidence) + " confidence",
                        PlayerOrTeam = game.MatchupLabel,
                        Why = Explain.Short(game, sim)
                    };
                })
                .OrderByDescending(x => x.ModelProb)
                .ToList();

            PicksList.ItemsSource = modelOnly;
            SummaryText.Text = modelOnly.Count == 0
                ? "No forecasts yet. Tucker needs scores, ratings and a roster first - open Home and press Refresh."
                : $"{modelOnly.Count} model picks, ranked by confidence. No Kalshi prices were available " +
                  $"({Services.Hub.Sources["Kalshi markets"].StatusText}), so no price comparison is shown here.";
        }
        catch (Exception ex)
        {
            SummaryText.Text = $"Scan failed: {ex.Message}";
        }
    }
}
