using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class HistoryPage : Page
{
    public HistoryPage()
    {
        InitializeComponent();
        Loaded += (_, _) => _ = LoadAsync();
    }

    private Task LoadAsync()
    {
        var preds = Services.Db.GetPredictions();
        var idx = FilterCombo.SelectedIndex;
        preds = idx switch
        {
            1 => preds.Where(p => p.Status == PredictionStatus.Open).ToList(),
            2 => preds.Where(p => p.Status == PredictionStatus.Settled).ToList(),
            3 => preds.Where(p => p.ParentId != 0).ToList(),
            _ => preds
        };
        HistoryList.ItemsSource = preds;
        return Task.CompletedTask;
    }

    private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e) => _ = LoadAsync();
}
