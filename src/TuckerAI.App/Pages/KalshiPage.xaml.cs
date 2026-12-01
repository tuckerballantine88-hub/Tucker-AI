using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class KalshiPage : Page
{
    public KalshiPage()
    {
        InitializeComponent();
        Loaded += (_, _) => _ = LoadAsync();
        Services.Hub.MarketsChanged += OnChanged;
        Unloaded += (_, _) => Services.Hub.MarketsChanged -= OnChanged;
    }

    private void OnChanged() => _ = LoadAsync();

    private Task LoadAsync()
    {
        var health = Services.Hub.Sources["Kalshi markets"];
        var markets = Services.Hub.Markets;
        MarketsList.ItemsSource = markets.OrderByDescending(m => m.VolumeLong).Take(80).ToList();

        StatusText.Text = markets.Count == 0
            ? $"No NFL markets available right now. ({health.StatusText}) Tucker shows no prices rather than stale or invented ones. Kalshi public data may be rate-limited or temporarily unavailable."
            : $"{markets.Count} open NFL markets retrieved at {health.LastSuccessUtc?.ToLocalTime():HH:mm}. Volume-ranked; player props and game markets appear when listed on Kalshi's public API.";

        return Task.CompletedTask;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        _ = Services.Hub.RefreshMarketsAsync();
        Services.Sounds.Play("ui_select");
    }
}
