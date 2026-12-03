using Microsoft.UI.Xaml;
using TuckerAI.Core;

namespace TuckerAI.App;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        RequestedTheme = ApplicationTheme.Dark;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Services.Init();

        // First launch shows the 9-step guided introduction, then the main window.
        if (Services.Db.GetSetting("onboarded") != "1")
        {
            var onboarding = new OnboardingWindow();
            onboarding.Closed += (_, _) =>
            {
                // Seen once is enough - never shown again, even if skipped.
                Services.Db.SetSetting("onboarded", "1");
                ShowMainWindow();
            };
            onboarding.Activate();
            return;
        }

        ShowMainWindow();
    }

    private static void ShowMainWindow()
    {
        Services.Main = new MainWindow();
        Services.Main.Activate();
    }
}
