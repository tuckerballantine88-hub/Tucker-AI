using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class WhatIfPage : Page
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private List<Game> _games = new();

    public WhatIfPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _games = Services.Hub.Scoreboard.Where(g => !g.IsFinished).ToList();
            GameCombo.ItemsSource = _games.Select(g => $"{g.MatchupLabel} - {g.KickoffLine}").ToList();
            if (_games.Count > 0) GameCombo.SelectedIndex = 0;
            else ComparisonText.Text = "No upcoming games in the data yet - load the schedule first.";
        };
    }

    private void Game_SelectionChanged(object sender, SelectionChangedEventArgs e) { }

    private WhatIfScenario ReadScenario()
    {
        var w = new WhatIfScenario();
        if (QbOutHome.IsChecked == true) w.QbOutHome = true;
        if (Rb1OutHome.IsChecked == true) w.Rb1OutHome = true;
        if (Wr1OutHome.IsChecked == true) w.Wr1OutHome = true;
        if (OlInjuryHome.IsChecked == true) w.OlInjuryHome = true;
        if (QbOutAway.IsChecked == true) w.QbOutAway = true;
        if (Rb1OutAway.IsChecked == true) w.Rb1OutAway = true;
        if (Wr1OutAway.IsChecked == true) w.Wr1OutAway = true;
        if (OlInjuryAway.IsChecked == true) w.OlInjuryAway = true;
        if (WeatherWorse.IsChecked == true) w.WeatherWorse = true;
        if (SlowPace.IsChecked == true) w.SlowPace = true;
        if (HomeTrailing.IsChecked == true) w.HomeTrailingScript = true;
        return w;
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        var idx = GameCombo.SelectedIndex;
        if (idx < 0 || idx >= _games.Count) return;
        var game = _games[idx];
        var scenario = ReadScenario();
        ComparisonText.Text = "Running baseline and scenario simulations (25,000 trials each)...";

        try
        {
            if (Services.Hub.Ratings.Count == 0)
                await Services.Hub.RefreshRatingsAsync().ConfigureAwait(true);

            var baselineInput = await Services.BuildBaselineInputAsync(game, 25000, 777001).ConfigureAwait(true);
            var scenarioInput = await Services.BuildBaselineInputAsync(game, 25000, 777002).ConfigureAwait(true);
            scenarioInput.WhatIf = scenario;
            scenarioInput.ScenarioLabel = "What-if scenario (HYPOTHETICAL)";

            var (baseline, modified) = await Task.Run(() =>
                (Services.Engine.Run(baselineInput), Services.Engine.Run(scenarioInput))).ConfigureAwait(true);

            var affected = modified.Players
                .Zip(baseline.Players, (m, b) => (m, b))
                .Where(x => x.m.Name == x.b.Name)
                .Select(x => (x.m, delta: x.m.AnytimeTdProb - x.b.AnytimeTdProb))
                .Where(x => Math.Abs(x.delta) > 0.02)
                .Take(6).ToList();

            ComparisonText.Text =
                "HYPOTHETICAL - not real news.\n\n" +
                $"Baseline: home win {baseline.HomeWinProb:P0}, expected {baseline.ExpectedHome:F1}-{baseline.ExpectedAway:F1}, total {baseline.TotalMean:F1}\n" +
                $"Scenario: home win {modified.HomeWinProb:P0}, expected {modified.ExpectedHome:F1}-{modified.ExpectedAway:F1}, total {modified.TotalMean:F1}\n" +
                $"Win probability shift: {(modified.HomeWinProb - baseline.HomeWinProb):+0.0%;-0.0%}\n\n" +
                (affected.Count == 0
                    ? "No individual player probabilities moved by more than 2 points under this scenario."
                    : "Affected players:\n" + string.Join("\n", affected.Select(a =>
                        $"{a.m.Name}: anytime TD probability moved {(a.delta >= 0 ? "+" : "")}{a.delta:P1}")) +
                        "\n\nMarkets for this game would re-price under the scenario - open the Game Center to compare against current Kalshi prices.");
        }
        catch (Exception ex)
        {
            ComparisonText.Text = $"Comparison failed: {ex.Message}";
        }
    }
}
