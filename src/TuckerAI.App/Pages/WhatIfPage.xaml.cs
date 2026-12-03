using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

/// <summary>
/// The What-If Lab researches its own scenarios: it runs the baseline, then every
/// documented scenario, and reports which ones would actually change the pick.
/// The checkboxes on the page are optional extras; nothing has to be chosen.
/// </summary>
public sealed partial class WhatIfPage : Page
{
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private List<Game> _games = new();

    public WhatIfPage()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadGames();
    }

    private void LoadGames()
    {
        try
        {
            _games = Services.Hub.Scoreboard.Where(g => !g.IsFinished)
                .Concat(Services.Hub.WeekSchedule.Values.SelectMany(v => v).Where(g => !g.IsFinished))
                .GroupBy(g => g.Id).Select(g => g.First())
                .OrderBy(g => g.StartTimeUtc).ToList();

            GameCombo.ItemsSource = _games.Select(g => $"{g.MatchupLabel} - {g.KickoffLine}").ToList();
            if (_games.Count > 0)
            {
                GameCombo.SelectedIndex = 0;
                ComparisonText.Text = "Press Run comparison. Tucker tests every scenario itself - you never have to choose one.";
            }
            else
            {
                ComparisonText.Text = "No upcoming games in the data yet - open Home, press Refresh, then come back.";
            }
        }
        catch (Exception ex)
        {
            ComparisonText.Text = $"Games could not be loaded: {ex.Message}";
        }
    }

    private static void Game_SelectionChanged(object sender, SelectionChangedEventArgs e) { }

    /// <summary>Every scenario Tucker researches automatically, plus any extras ticked.</summary>
    private List<(string Name, WhatIfScenario Scenario)> Scenarios()
    {
        var list = new List<(string, WhatIfScenario)>
        {
            ("Home QB out", new WhatIfScenario { QbOutHome = true }),
            ("Away QB out", new WhatIfScenario { QbOutAway = true }),
            ("Home RB1 and WR1 out", new WhatIfScenario { Rb1OutHome = true, Wr1OutHome = true }),
            ("Away RB1 and WR1 out", new WhatIfScenario { Rb1OutAway = true, Wr1OutAway = true }),
            ("Home offensive-line injuries", new WhatIfScenario { OlInjuryHome = true }),
            ("Weather turns worse", new WhatIfScenario { WeatherWorse = true }),
            ("Slow-paced game", new WhatIfScenario { SlowPace = true }),
            ("Home plays from behind", new WhatIfScenario { HomeTrailingScript = true })
        };

        if (QbOutHome.IsChecked == true) list.Add(("Home QB out (ticked)", new WhatIfScenario { QbOutHome = true }));
        if (QbOutAway.IsChecked == true) list.Add(("Away QB out (ticked)", new WhatIfScenario { QbOutAway = true }));
        if (Wr1OutHome.IsChecked == true) list.Add(("Home WR1 out", new WhatIfScenario { Wr1OutHome = true }));
        if (Rb1OutHome.IsChecked == true) list.Add(("Home RB1 out", new WhatIfScenario { Rb1OutHome = true }));
        if (OlInjuryHome.IsChecked == true) list.Add(("Home line injuries (ticked)", new WhatIfScenario { OlInjuryHome = true }));
        if (Wr1OutAway.IsChecked == true) list.Add(("Away WR1 out", new WhatIfScenario { Wr1OutAway = true }));
        if (Rb1OutAway.IsChecked == true) list.Add(("Away RB1 out", new WhatIfScenario { Rb1OutAway = true }));
        if (OlInjuryAway.IsChecked == true) list.Add(("Away line injuries", new WhatIfScenario { OlInjuryAway = true }));
        if (WeatherWorse.IsChecked == true) list.Add(("Worse weather (ticked)", new WhatIfScenario { WeatherWorse = true }));
        if (SlowPace.IsChecked == true) list.Add(("Slow pace (ticked)", new WhatIfScenario { SlowPace = true }));
        if (HomeTrailing.IsChecked == true) list.Add(("Home behind (ticked)", new WhatIfScenario { HomeTrailingScript = true }));
        return list;
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        var idx = GameCombo.SelectedIndex;
        if (idx < 0 || idx >= _games.Count) return;
        var game = _games[idx];

        ComparisonText.Text = "Tucker is running the baseline and every scenario...";
        try
        {
            if (Services.Hub.Ratings.Count == 0)
                await Services.Hub.RefreshRatingsAsync().ConfigureAwait(true);

            var baselineInput = await Services.BuildBaselineInputAsync(game, 8000, 777001).ConfigureAwait(true);
            var baseline = await Task.Run(() => Services.Engine.Run(baselineInput)).ConfigureAwait(true);

            var findings = new List<(string Name, double Shift, double Home, double Total)>();
            foreach (var (name, scenario) in Scenarios())
            {
                var input = await Services.BuildBaselineInputAsync(game, 8000, 777002).ConfigureAwait(true);
                input.WhatIf = scenario;
                input.ScenarioLabel = name + " (HYPOTHETICAL)";
                var sim = await Task.Run(() => Services.Engine.Run(input)).ConfigureAwait(true);
                findings.Add((name, (sim.HomeWinProb - baseline.HomeWinProb) * 100, sim.HomeWinProb, sim.TotalMean));
            }

            var ranked = findings.OrderByDescending(f => Math.Abs(f.Shift)).ToList();
            var lines = new List<string>
            {
                "HYPOTHETICAL RESEARCH - these are not news and not real injuries.",
                "",
                $"Baseline: {Explain.Short(game, baseline)}",
                ""
            };

            foreach (var f in ranked.Take(4))
                lines.Add($"{f.Name}: home win moves {f.Shift:+0.0;-0.0} points to {f.Home:P0}, total {f.Total:F1}");

            var quiet = ranked.Skip(4).Where(f => Math.Abs(f.Shift) < 0.5).Select(f => f.Name).ToList();
            if (quiet.Count > 0)
                lines.Add("\nBarely moves the pick: " + string.Join(", ", quiet));

            var biggest = ranked.FirstOrDefault();
            lines.Add(biggest == default
                ? "\nNo scenario changed the pick meaningfully - this game looks stable."
                : $"\nBiggest lever: {biggest.Name}. If that happened, Tucker's read of this game would change the most.");

            ComparisonText.Text = string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            ComparisonText.Text = $"Comparison failed: {ex.Message}";
        }
    }
}
