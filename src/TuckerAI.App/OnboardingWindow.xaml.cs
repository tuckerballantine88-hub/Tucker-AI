using Microsoft.UI.Xaml;
using TuckerAI.Core;

namespace TuckerAI.App;

public sealed partial class OnboardingWindow : Window
{
    private int _step;

    private static readonly (string Title, string Body, string Note)[] Steps =
    {
        ("1. What Tucker AI does",
         "Tucker AI researches NFL games, statistics, injuries, news and Kalshi markets, then runs statistical simulations to estimate probabilities. Tucker, your assistant, explains everything in plain language and keeps watching for changes while the app is open.",
         "Tucker AI never places bets or submits orders. Every decision stays with you."),
        ("2. How predictions work",
         "The prediction engine combines team ratings (recent offensive and defensive performance), injuries, weather and player usage into a full statistical model. Every prediction is saved with its data, timestamp and assumptions before the game begins.",
         "Predictions are estimates - never guarantees."),
        ("3. How simulations work",
         "A Monte Carlo simulation replays a game thousands of times, each with slightly different conditions, based on real ratings and usage. The share of replays where something happens is its estimated probability. More trials reduce noise but cannot fix model error.",
         "Typical run: 25,000 trials in seconds. You can raise it to 1,000,000."),
        ("4. How live alerts work",
         "While Tucker AI is open it monitors scores, injuries and news. When something meaningful happens - like a quarterback being ruled out - Tucker reruns the affected simulation automatically, records a new prediction version, and pops in to explain what changed.",
         "You control alert levels in Settings: critical only, all updates, or quiet mode."),
        ("5. Understanding market probabilities",
         "On Kalshi, a YES contract pays $1 if the event happens and $0 if it doesn't. Its price in cents roughly equals the market's implied probability. When Tucker's model probability is meaningfully higher than an executable price (after fees and spread), it may flag a potential opportunity - always as a research suggestion, never a promise.",
         "Tucker only compares equivalent contract outcomes and only uses verified prices."),
        ("6. Using Tucker, your AI assistant",
         "Click the little white character in the bottom-right corner any time. Tucker answers from the app's actual data, explains statistics for beginners, and can walk you through any page. For full conversational answers you can install the free Ollama runtime and a local model - otherwise Tucker answers in data-grounded Guide Mode.",
         "AI inference runs locally on this PC. No cloud AI is required."),
        ("7. Responsible gambling",
         "Predictions are estimates. Simulations cannot guarantee outcomes. Gambling involves real financial risk - never wager money you cannot afford to lose, and never chase losses. Tucker AI is a research tool, not a financial guarantee.",
         "United States: National Problem Gambling Helpline - call or text 1-800-GAMBLER. Verify local resources in your area."),
        ("8. Data sources and limitations",
         "Tucker AI uses free public sources: ESPN's public API for scores, schedules and injuries, nflverse open datasets for historical results, public news feeds, and Kalshi's public market data. Free sources have limits and occasional downtime - the status bar always shows each source's health honestly.",
         "When a source is unavailable, Tucker says so rather than showing stale data as current."),
        ("9. Privacy and local AI",
         "No account is required and no personal data leaves this PC. There are no passwords, payment details or betting accounts stored. The optional local AI model runs entirely on your own computer.",
         "You can clear cached data any time in Settings - your prediction history is never deleted.")
    };

    public OnboardingWindow()
    {
        InitializeComponent();
        Title = "Welcome to Tucker AI";
        ShowStep(0);
    }

    private void ShowStep(int index)
    {
        _step = Math.Clamp(index, 0, Steps.Length - 1);
        var (title, body, note) = Steps[_step];
        StepTitle.Text = title;
        StepBody.Text = body;
        StepNote.Text = note;
        BackButton.IsEnabled = _step > 0;
        NextButton.Content = _step == Steps.Length - 1 ? "Finish" : "Next";
        Title = $"Welcome to Tucker AI - step {_step + 1} of {Steps.Length}";
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowStep(_step - 1);

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        Services.Sounds.Play("ui_confirm");
        if (_step == Steps.Length - 1) Finish();
        else ShowStep(_step + 1);
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => Finish();

    private void Finish()
    {
        Services.Db.SetSetting("onboarded", "1");
        Close();
    }
}
