using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

/// <summary>
/// Tucker's honest report card. Finished games settle their predictions first, so
/// the record always reflects real results. Every percentage is shown with its
/// sample size and a Wilson confidence interval, and the confidence check shows
/// whether stronger picks really do hit more often.
/// </summary>
public sealed partial class PerformancePage : Page
{
    public PerformancePage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh_Click(this, new RoutedEventArgs());
    }

    /// <summary>Grades every open prediction whose game has finished.</summary>
    private static int SettleFinished()
    {
        int settled = 0;
        try
        {
            foreach (var p in Services.Db.GetPredictions().Where(p => p.Status == PredictionStatus.Open))
            {
                var game = Services.Hub.FindGame(p.GameId);
                if (game?.IsFinished != true) continue;

                bool homeWon = game.HomeScore > game.AwayScore;
                bool pickedHome = p.Selection.Contains(game.Home.Abbreviation, StringComparison.OrdinalIgnoreCase);
                Services.Db.SettlePrediction(p.Id, pickedHome == homeWon);
                settled++;
            }
            if (settled > 0) Services.Log($"Performance: settled {settled} prediction(s)");
        }
        catch (Exception ex)
        {
            Services.Log("Performance: settling failed: " + ex.Message);
        }
        return settled;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        int graded = SettleFinished();

        var all = Services.Db.GetPredictions();
        var settled = all.Where(p => p.Status == PredictionStatus.Settled).ToList();

        if (settled.Count == 0)
        {
            LiveMetricsText.Text = all.Count == 0
                ? "No predictions saved yet. Tucker forecasts every upcoming game on Home, in the Simulation Lab and in Top Picks, and saves each one automatically."
                : $"{all.Count} prediction(s) saved and waiting for their games to finish. " +
                  "Accuracy is only shown once games settle - a percentage without a sample size is meaningless.";
            BandsText.Text = "Waiting for settled predictions.";
            ConfidenceText.Text = "Waiting for settled predictions.";
            return;
        }

        var items = settled.Select(p => (prob: p.ModelProb, hit: p.Outcome == 1)).ToList();
        int hits = items.Count(i => i.hit);
        var (lo, hi) = Distributions.WilsonInterval(hits, items.Count);
        double brier = Distributions.BrierScore(items);
        double logLoss = Distributions.LogLoss(items);

        LiveMetricsText.Text =
            $"Graded predictions: {items.Count}  |  correct: {hits}  |  accuracy: {(double)hits / items.Count:P1}\n" +
            $"95% confidence interval (Wilson): {lo:P1} - {hi:P1}\n" +
            $"Brier score: {brier:F3} (0 = perfect, 0.25 = always guessing 50/50)\n" +
            $"Log loss: {logLoss:F3}\n" +
            (graded > 0 ? $"{graded} prediction(s) were graded just now, as their games finished." : "Every finished game is already graded.");

        var bands = settled.GroupBy(p => p.ModelProb switch
        {
            < 0.55 => "Under 55%",
            < 0.65 => "55-65%",
            < 0.75 => "65-75%",
            _ => "75%+"
        }).OrderBy(g => g.Key).ToList();

        BandsText.Text = string.Join("\n", bands.Select(g =>
        {
            int bandHits = g.Count(p => p.Outcome == 1);
            var (bl, bh) = Distributions.WilsonInterval(bandHits, g.Count());
            return $"{g.Key}: {bandHits}/{g.Count()} correct ({(double)bandHits / g.Count():P1}, CI {bl:P0}-{bh:P0})";
        }));

        var confidence = new StringBuilder();
        confidence.AppendLine("Confidence check - do Tucker's stronger picks actually hit more often?");
        if (bands.Count > 1)
        {
            var strongest = bands.OrderByDescending(g => g.Count(p => p.Outcome == 1) / (double)g.Count()).First();
            var weakest = bands.OrderBy(g => g.Count(p => p.Outcome == 1) / (double)g.Count()).First();
            confidence.AppendLine($"Best band: {strongest.Key} at {(double)strongest.Count(p => p.Outcome == 1) / strongest.Count():P0} ({strongest.Count()} picks).");
            confidence.AppendLine($"Weakest band: {weakest.Key} at {(double)weakest.Count(p => p.Outcome == 1) / weakest.Count():P0} ({weakest.Count()} picks).");
        }
        else
        {
            confidence.AppendLine($"Only one confidence band so far ({bands[0].Key}) - more games need to settle before the bands can be compared.");
        }
        confidence.Append(settled.Count < 30
            ? $"Only {settled.Count} graded picks so far: treat every number here as provisional until at least 30 games settle."
            : "The gap between bands is Tucker's calibration, and it is shown honestly as more games settle.");
        ConfidenceText.Text = confidence.ToString();
    }

    private async void Backtest_Click(object sender, RoutedEventArgs e)
    {
        BacktestButton.IsEnabled = false;
        BacktestProgress.Visibility = Visibility.Visible;
        BacktestText.Text = "Downloading nflverse historical results and simulating recent games...";
        try
        {
            var result = await Task.Run(() => Backtester.RunAsync(
                new NflverseClient(), testGames: 100, simsPerGame: 2000,
                progress: msg => _ = DispatcherQueue.TryEnqueue(() => BacktestText.Text = msg))).ConfigureAwait(true);

            BacktestText.Text =
                $"Backtest complete over {result.Games} historical games (ratings built chronologically):\n" +
                $"Tucker model accuracy: {result.Accuracy:P1} (95% CI {result.AccuracyCi.lo:P0}-{result.AccuracyCi.hi:P0})\n" +
                $"Baseline (always pick home): {result.BaselineAccuracy:P1}\n" +
                $"Brier score: {result.Brier:F3}\n" +
                (double.IsNaN(result.Accuracy) ? "" :
                    result.Accuracy > result.BaselineAccuracy + 0.05
                        ? "The model beat the simple baseline by a meaningful margin in this historical test."
                        : result.Accuracy < result.BaselineAccuracy
                            ? "The model UNDERPERFORMED the simple home-team baseline here - treat its estimates with extra caution."
                            : "The model performed close to the simple home-team baseline on this sample.");
        }
        catch (Exception ex)
        {
            BacktestText.Text = $"Backtest failed: {ex.Message}. The nflverse dataset may be unreachable - try again later.";
        }
        finally
        {
            BacktestButton.IsEnabled = true;
            BacktestProgress.Visibility = Visibility.Collapsed;
        }
    }
}
