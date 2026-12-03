using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Windowing;
using TuckerAI.Core;
using Windows.UI.ViewManagement;

namespace TuckerAI.App;

public sealed partial class MainWindow : Window
{
    private NotificationItem? _currentToast;

    public MainWindow()
    {
        Services.Log("MainWindow: initialising");
        InitializeComponent();
        Title = "TUCKER AI — The Ultimate NFL Intelligence System";

        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
            if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
            AppWindow.TitleBar.ForegroundColor = new Windows.UI.Color { A = 255, R = 245, G = 242, B = 234 };
            AppWindow.TitleBar.BackgroundColor = new Windows.UI.Color { A = 255, R = 20, G = 22, B = 27 };
        }
        catch (Exception) { /* title bar styling is decorative */ }

        Services.Main = this;
        Services.Notifier.TuckerAppeared += OnTuckerAppeared;
        Services.Hub.StatusChanged += OnStatusChanged;
        Services.Hub.MonitoringMessage += OnMonitoringMessage;
        Tucker.Clicked += () => Navigate("chat");

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(20);
        timer.Tick += (_, _) => UpdateStatus();
        timer.Start();

        // Navigate only once the window is actually activated, so a page that
        // fails to load can never leave a window that never appears.
        Activated += OnFirstActivated;
        Services.Log("MainWindow: created");
    }

    private bool _opened;

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_opened) return;
        _opened = true;
        try
        {
            Navigate("home");
            UpdateStatus();
            Services.Log("MainWindow: Home page shown");
        }
        catch (Exception ex)
        {
            Services.Log("MainWindow: Home page failed: " + ex);
        }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is NavigationViewItem item && item.Tag is string tag)
            Navigate(tag);
    }

    private static readonly Dictionary<string, Type> _pages = new()
    {
        ["home"] = typeof(Pages.HomePage),
        ["live"] = typeof(Pages.LiveGamesPage),
        ["schedule"] = typeof(Pages.SchedulePage),
        ["gamecenter"] = typeof(Pages.GameCenterPage),
        ["players"] = typeof(Pages.PlayersPage),
        ["intelligence"] = typeof(Pages.IntelligencePage),
        ["picks"] = typeof(Pages.PicksPage),
        ["simulation"] = typeof(Pages.SimulationLabPage),
        ["whatif"] = typeof(Pages.WhatIfPage),
        ["kalshi"] = typeof(Pages.KalshiPage),
        ["liveintel"] = typeof(Pages.LiveIntelligencePage),
        ["history"] = typeof(Pages.HistoryPage),
        ["performance"] = typeof(Pages.PerformancePage),
        ["chat"] = typeof(Pages.ChatPage),
        ["settings"] = typeof(Pages.SettingsPage)
    };

    public void Navigate(string tag, object? parameter = null)
    {
        try
        {
            if (!_pages.TryGetValue(tag, out var pageType)) return;
            if (parameter is null && ContentFrame.Content?.GetType() == pageType) return;
            Services.Sounds.Play("ui_nav");
            ContentFrame.Navigate(pageType, parameter, new EntranceNavigationTransitionInfo());
        }
        catch (Exception ex)
        {
            Services.Log($"MainWindow: navigating to '{tag}' failed: " + ex);
        }
    }

    public void NavigateToGameCenter(string gameId)
    {
        try
        {
            Services.Sounds.Play("ui_confirm");
            if (ContentFrame.Content is Pages.GameCenterPage gc) gc.LoadGame(gameId);
            else ContentFrame.Navigate(typeof(Pages.GameCenterPage), gameId, new EntranceNavigationTransitionInfo());
        }
        catch (Exception ex)
        {
            Services.Log("MainWindow: game center navigation failed: " + ex);
        }
    }

    private void OnTuckerAppeared(NotificationItem item)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            Tucker.Excite(true);
            ShowToast(item);
            Services.Sounds.Play(item.Kind switch
            {
                "Injury" => "alert_injury",
                "Opportunity" => "alert_opportunity",
                "Simulation" => "sim_done",
                _ => "alert_generic"
            });
        });
    }

    private void ShowToast(NotificationItem item)
    {
        _currentToast = item;
        ToastTitle.Text = item.Title;
        ToastBody.Text = item.Body;
        ToastPanel.Visibility = Visibility.Visible;
        var hide = DispatcherQueue.CreateTimer();
        hide.Interval = TimeSpan.FromSeconds(12);
        hide.IsRepeating = false;
        hide.Tick += (_, _) => DispatcherQueue.TryEnqueue(() => ToastPanel.Visibility = Visibility.Collapsed);
        hide.Start();
    }

    private void ToastOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_currentToast is null) return;
        ToastPanel.Visibility = Visibility.Collapsed;

        var payload = _currentToast.PayloadId ?? "";
        var game = Services.Hub.Scoreboard.FirstOrDefault(g =>
            string.Equals(g.Home.Abbreviation, payload, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(g.Away.Abbreviation, payload, StringComparison.OrdinalIgnoreCase));
        if (game is not null)
            NavigateToGameCenter(game.Id);
        else if (payload.Length > 0 && payload.All(char.IsDigit))
            NavigateToGameCenter(payload);
        else
            Navigate("history");
    }

    private void OnStatusChanged(string source) => DispatcherQueue.TryEnqueue(UpdateStatus);
    private void OnMonitoringMessage(string message) => DispatcherQueue.TryEnqueue(UpdateStatus);

    private void UpdateStatus()
    {
        var last = Services.Hub.LastFullRefreshUtc;
        var lastText = last == default ? "not yet" : $"{(DateTime.UtcNow - last).TotalMinutes:F0} min ago";
        var mode = Services.Brain.ActiveMode;
        StatusText.Text = $"{Services.Hub.HealthSummary()}  ·  Last scoreboard refresh: {lastText}  ·  {mode}  ·  Tucker never places bets.";
    }
}
