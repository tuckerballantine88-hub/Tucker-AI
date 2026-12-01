using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class PerformancePage : Page
{
    public PerformancePage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh_Click(this, new RoutedEventArgs());
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        var settled = Services.Db.GetPredictions().Where(p => p.Status == PredictionStatus.Settled).ToList();
        if (settled.Count == 0)
        {
            LiveMetricsText.Text = "No settled predictions yet. Accuracy percentages without sample sizes are meaningless - Tucker reports them together once games settle.";
            BandsText.Text = "Waiting for settled predictions.";
            return;
        }

        var items = settled.Select(p => (prob: p.ModelProb, hit: p.Outcome == 1)).ToList();
        int hits = items.Count(i => i.hit);
        var (lo, hi) = Distributions.WilsonInterval(hits, items.Count);
        double brier = Distributions.BrierScore(items);
        double logLoss = Distributions.LogLoss(items);

        LiveMetricsText.Text =
            $"Predictions settled: {items.Count}  |  correct: {hits}  |  accuracy: {(double)hits / items.Count:P1}\n" +
            $"95% confidence interval (Wilson): {lo:P1} - {hi:P1}\n" +
            $"Brier score: {brier:F3} (0 = perfect, 0.25 = always guess 50/50)\n" +
            $"Log loss: {logLoss:F3}\n" +
            "Only predictions made with a verified market price are eligible for edge/ROI claims - Tucker keeps these separated.";

        var bands = settled.GroupBy(p => p.ModelProb switch
        {
            < 0.55 => "Under 55%",
            < 0.65 => "55-65%",
            < 0.75 => "65-75%",
            _ => "75%+"
        }).OrderBy(g => g.Key).ToList();
        BandsText.Text = string.Join("\n", bands.Select(g =>
        {
            int h = g.Count(p => p.Outcome == 1);
            var (bl, bh) = Distributions.WilsonInterval(h, g.Count());
            return $"{g.Key}: {h}/{g.Count()} correct ({(double)h / g.Count():P1}, CI {bl:P0}-{bh:P0})";
        }));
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
                progress: msg => _ = _dispatcher.TryEnqueue(() => BacktestText.Text = msg))).ConfigureAwait(true);

            BacktestText.Text =
                $"Backtest complete over {result.Games} historical games (recent seasons, ratings built chronologically):\n" +
                $"Tucker model accuracy: {result.Accuracy:P1} (95% CI {result.AccuracyCi.lo:P0}-{result.AccuracyCi.hi:P0})\n" +
                $"Baseline (always pick home): {result.BaselineAccuracy:P1}\n" +
                $"Brier score: {result.Brier:F3}\n" +
                (double.IsNaN(result.Accuracy) ? "" :
                    result.Accuracy > result.BaselineAccuracy + 0.05
                        ? "The model beat the simple baseline by a meaningful margin in this historical test."
                        : result.Accuracy < result.BaselineAccuracy
                            ? "The model UNDERPERFORMED the simple home-team baseline in this test - treat its estimates with extra caution."
                            : "The model performed close to the simple home-team baseline on this historical sample.");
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

    private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
}
