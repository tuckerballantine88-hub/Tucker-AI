using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TuckerAI.Core;

namespace TuckerAI.App;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        RequestedTheme = ApplicationTheme.Dark;

        // Never let an exception leave the user with a silent, frozen window:
        // record it in the startup log and keep the app alive.
        UnhandledException += (_, e) =>
        {
            Services.Log("UNHANDLED: " + e.Exception);
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Services.Log("App: launched");

        try
        {
            Services.Init();
        }
        catch (Exception ex)
        {
            Services.Log("App: startup failed: " + ex);
            ShowMessage("Tucker AI could not start", ex, "Services could not be initialised.");
            return;
        }

        // The main window is created and shown first, so the app is usable even
        // if the welcome tour is closed, skipped or fails. Creating a window from
        // the tour window's Closed handler is what made the app freeze before.
        try
        {
            var main = new MainWindow();
            Services.Main = main;
            main.Activate();
            Services.Log("App: main window shown");
        }
        catch (Exception ex)
        {
            Services.Log("App: main window failed: " + ex);
            ShowMessage("Tucker AI could not open its window", ex, "The main window failed to load.");
            return;
        }

        if (Services.Db.GetSetting("onboarded") != "1")
        {
            try
            {
                var onboarding = new OnboardingWindow();
                onboarding.Closed += (_, _) =>
                {
                    // Seen once is enough - never shown again, even if skipped.
                    Services.Db.SetSetting("onboarded", "1");
                    Services.Log("App: onboarding closed");
                };
                onboarding.Activate();
                Services.Log("App: onboarding shown");
            }
            catch (Exception ex)
            {
                Services.Log("App: onboarding failed: " + ex);
                Services.Db.SetSetting("onboarded", "1");
            }
        }
    }

    /// <summary>Shows the problem instead of leaving a frozen window with no explanation.</summary>
    private static void ShowMessage(string title, Exception ex, string summary)
    {
        try
        {
            var text = new TextBlock
            {
                Text = $"{summary}\n\n{ex.GetType().Name}: {ex.Message}\n\n" +
                       $"A full trace was written to:\n{Services.LogPath}\n\n" +
                       "Close this window, then send that file so the cause can be fixed.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(24)
            };
            var window = new Window
            {
                Title = title,
                Content = text
            };
            window.Activate();
        }
        catch (Exception)
        {
            // Nothing left to do: the log already holds the details.
        }
    }
}
