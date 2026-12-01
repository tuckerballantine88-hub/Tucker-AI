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

        if (Services.Db.GetSetting("onboarded") != "1")
        {
            var onboarding = new OnboardingWindow();
            onboarding.Activate();
        }

        Services.Main = new MainWindow();
        Services.Main.Activate();
    }
}
