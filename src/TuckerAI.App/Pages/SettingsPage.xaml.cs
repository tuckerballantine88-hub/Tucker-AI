using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Load();
    }

    private void Load()
    {
        BeginnerToggle.IsOn = Services.BeginnerMode;
        MotionToggle.IsOn = Services.ReducedMotion;
        SoundToggle.IsOn = Services.Sounds.Enabled;
        VolumeSlider.Value = Services.Sounds.Volume;
        StakeToggle.IsOn = Services.SuggestStakes;
        AlertCombo.SelectedIndex = Services.Notifier.Preference switch
        {
            TuckerNotifier.AlertPreference.CriticalOnly => 1,
            TuckerNotifier.AlertPreference.AllUpdates => 2,
            TuckerNotifier.AlertPreference.Quiet => 3,
            TuckerNotifier.AlertPreference.Disabled => 4,
            _ => 0
        };
        OllamaUrlBox.Text = Services.Brain.OllamaUrl;
        ModelBox.Text = Services.Brain.Model;
        AiStatusText.Text = Services.Brain.ActiveMode +
            (Services.Brain.AvailableModels.Count > 0 ? $" - available models: {string.Join(", ", Services.Brain.AvailableModels.Take(5))}" : "");

        AboutText.Text =
            $"Tucker AI 1.0.0 - The Ultimate NFL Intelligence System\n" +
            $"Local AI: {(Services.Brain.OllamaAvailable ? Services.Brain.Model + " via Ollama" : "Guide Mode (data-grounded, offline)")}\n" +
            $"Statistical engine: {MonteCarloEngine.ModelVersion}\n" +
            $"Typography: Exo 2 (SIL Open Font License 1.1 - see bundled license)\n" +
            $"Interface sounds: original synthesized audio created for Tucker AI\n" +
            $"Data sources: ESPN public API (scores, schedule, injuries), nflverse games.csv (historical results, ratings, backtesting), public RSS news feeds, Kalshi public REST API (read-only markets)\n" +
            $"Storage: local SQLite at {Database.DefaultPath()}\n" +
            "Tucker AI is not affiliated with the NFL, ESPN, Kalshi or any data provider. No betting, ever.";
    }

    private void Save_Toggled(object sender, RoutedEventArgs e)
    {
        Services.BeginnerMode = BeginnerToggle.IsOn;
        Services.ReducedMotion = MotionToggle.IsOn;
        Services.Sounds.Enabled = SoundToggle.IsOn;
        Services.SuggestStakes = StakeToggle.IsOn;
        Services.Db.SetSetting("beginner_mode", BeginnerToggle.IsOn ? "1" : "0");
        Services.Db.SetSetting("reduced_motion", MotionToggle.IsOn ? "1" : "0");
        Services.Db.SetSetting("sounds_enabled", SoundToggle.IsOn ? "1" : "0");
        Services.Db.SetSetting("suggest_stakes", StakeToggle.IsOn ? "1" : "0");
    }

    private void Volume_Changed(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (!IsLoaded) return;
        Services.Sounds.Volume = VolumeSlider.Value;
        Services.Db.SetSetting("sounds_volume", VolumeSlider.Value.ToString("0.0"));
    }

    private void TestSound_Click(object sender, RoutedEventArgs e) => Services.Sounds.Play("ui_confirm");

    private void Alert_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        Services.Notifier.Preference = AlertCombo.SelectedIndex switch
        {
            1 => TuckerNotifier.AlertPreference.CriticalOnly,
            2 => TuckerNotifier.AlertPreference.AllUpdates,
            3 => TuckerNotifier.AlertPreference.Quiet,
            4 => TuckerNotifier.AlertPreference.Disabled,
            _ => TuckerNotifier.AlertPreference.ImportantAndCritical
        };
        Services.Db.SetSetting("alert_pref", Services.Notifier.Preference.ToString());
    }

    private void SaveModel_Click(object sender, RoutedEventArgs e)
    {
        Services.Brain.OllamaUrl = OllamaUrlBox.Text.Trim();
        Services.Brain.Model = ModelBox.Text.Trim();
        Services.Db.SetSetting("ollama_url", Services.Brain.OllamaUrl);
        Services.Db.SetSetting("ollama_model", Services.Brain.Model);
        Detect_Click(sender, e);
    }

    private async void Detect_Click(object sender, RoutedEventArgs e)
    {
        AiStatusText.Text = "Checking for a local model...";
        await Services.Brain.DetectOllamaAsync().ConfigureAwait(true);
        AiStatusText.Text = Services.Brain.ActiveMode +
            (Services.Brain.AvailableModels.Count > 0 ? $" - available models: {string.Join(", ", Services.Brain.AvailableModels.Take(5))}" : " - install Ollama and pull a model, then press Detect.");
        AboutText.Text = AboutText.Text;
        Load();
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        Services.Db.ClearCache();
        ClearStatusText.Text = "Cached simulations and market price history cleared. Prediction and notification history untouched.";
        Services.Sounds.Play("ui_confirm");
    }
}
