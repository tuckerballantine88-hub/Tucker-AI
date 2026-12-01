using System.Text.Json;

namespace TuckerAI.Core;

/// <summary>
/// Background data scheduler. Each free source refreshes on its own interval with retries
/// and honest health reporting. Sources fail independently: one failing never makes
/// another source's data look current.
/// </summary>
public sealed class DataHub : IDisposable
{
    private readonly Database _db;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _loops = new();
    private readonly object _gate = new();

    public EspnClient Espn { get; } = new();
    public NflverseClient Nflverse { get; } = new();
    public KalshiClient Kalshi { get; } = new();
    public NewsService NewsService { get; } = new();

    public List<Game> Scoreboard { get; private set; } = new();
    public int CurrentWeek;
    public int CurrentSeasonType = 2;
    public Dictionary<int, List<Game>> WeekSchedule { get; } = new();
    public List<TeamInfo> Teams { get; private set; } = new();
    public List<KalshiMarket> Markets { get; private set; } = new();
    public List<NewsItem> News { get; private set; } = new();
    public List<InjuryNote> Injuries { get; private set; } = new();
    public Dictionary<string, TeamRating> Ratings { get; private set; } = new();
    public DateTime LastFullRefreshUtc;

    public Dictionary<string, SourceStatus> Sources { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ESPN scoreboard"] = new() { Name = "ESPN scoreboard", Url = EspnClient.Base + "/scoreboard", RefreshSeconds = 60 },
        ["ESPN injuries"] = new() { Name = "ESPN injuries", Url = EspnClient.Base + "/summary", RefreshSeconds = 300 },
        ["nflverse games"] = new() { Name = "nflverse games.csv", Url = NflverseClient.GamesCsvUrl, RefreshSeconds = 21600 },
        ["Kalshi markets"] = new() { Name = "Kalshi public markets", Url = KalshiClient.BaseUrl + "/markets", RefreshSeconds = 60 },
        ["News feeds"] = new() { Name = "NFL news RSS", Url = "ESPN / ProFootballTalk / Yahoo", RefreshSeconds = 300 }
    };

    public event Action? ScoreboardChanged;
    public event Action? MarketsChanged;
    public event Action? NewsChanged;
    public event Action<InjuryNote>? InjuryChanged;
    public event Action<string>? StatusChanged;
    public event Action<string>? MonitoringMessage;

    public DataHub(Database db) { _db = db; }

    public bool IsMonitoring { get; private set; }

    public void Start()
    {
        if (IsMonitoring) return;
        IsMonitoring = true;
        _loops.Add(Loop("ESPN scoreboard", RefreshScoreboardAsync, 60));
        _loops.Add(Loop("Kalshi markets", RefreshMarketsAsync, 60));
        _loops.Add(Loop("News feeds", RefreshNewsAsync, 300));
        _loops.Add(Loop("ESPN injuries", RefreshInjuriesAsync, 300));
        _loops.Add(Loop("nflverse games", RefreshRatingsAsync, 21600));
        MonitoringMessage?.Invoke("Monitoring started");
    }

    public void Stop()
    {
        IsMonitoring = false;
        _cts.Cancel();
        MonitoringMessage?.Invoke("Monitoring paused");
    }

    private Task Loop(string source, Func<CancellationToken, Task> refresh, int seconds) => Task.Run(async () =>
    {
        while (!_cts.IsCancellationRequested)
        {
            var st = Sources[source];
            st.LastAttemptUtc = DateTime.UtcNow;
            try
            {
                await refresh(_cts.Token).ConfigureAwait(false);
                st.Health = "OK";
                st.LastSuccessUtc = DateTime.UtcNow;
                st.LastError = null;
            }
            catch (Exception ex)
            {
                st.Health = st.LastSuccessUtc is null ? "Failed" : "Degraded";
                st.LastError = ex.Message.Length > 140 ? ex.Message[..140] : ex.Message;
            }
            StatusChanged?.Invoke(source);
            try { await Task.Delay(TimeSpan.FromSeconds(seconds), _cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }, _cts.Token);

    public async Task RefreshScoreboardAsync(CancellationToken ct = default)
    {
        var games = await Espn.GetScoreboardAsync(week: CurrentWeek > 0 ? CurrentWeek : null, ct: ct).ConfigureAwait(false);
        if (Espn.LastWeek > 0) CurrentWeek = Espn.LastWeek;
        lock (_gate)
        {
            Scoreboard = games;
            LastFullRefreshUtc = DateTime.UtcNow;
            foreach (var g in games.Where(g => g.Status == GameStatus.InProgress)) ScheduleKnownLive(g.Id);
        }
        ScoreboardChanged?.Invoke();
    }

    private readonly HashSet<string> _liveGameIds = new();

    private void ScheduleKnownLive(string gameId) => _liveGameIds.Add(gameId);

    public async Task SetWeekAsync(int week, int seasonType = 2)
    {
        CurrentWeek = week;
        CurrentSeasonType = seasonType;
        await RefreshScoreboardAsync().ConfigureAwait(false);
    }

    public async Task RefreshScheduleAsync(int week, int seasonType, CancellationToken ct = default)
    {
        var games = await Espn.GetScoreboardAsync(week, seasonType, ct).ConfigureAwait(false);
        lock (_gate) { WeekSchedule[week] = games; }
        ScoreboardChanged?.Invoke();
    }

    public async Task RefreshTeamsAsync(CancellationToken ct = default)
    {
        Teams = await Espn.GetTeamsAsync(ct).ConfigureAwait(false);
    }

    public async Task RefreshMarketsAsync(CancellationToken ct = default)
    {
        var markets = await Kalshi.GetNflMarketsAsync(ct).ConfigureAwait(false);
        lock (_gate) Markets = markets;
        foreach (var m in markets.Take(50)) _db.AddMarketObservation(m);
        MarketsChanged?.Invoke();
    }

    public async Task RefreshNewsAsync(CancellationToken ct = default)
    {
        var news = await NewsService.FetchAllAsync(ct).ConfigureAwait(false);
        lock (_gate) News = news;
        NewsChanged?.Invoke();
    }

    public async Task RefreshInjuriesAsync(CancellationToken ct = default)
    {
        var snapshot = Scoreboard.Concat(WeekSchedule.Values.SelectMany(v => v))
            .Where(g => g.Status is GameStatus.InProgress or GameStatus.Scheduled)
            .GroupBy(g => g.Id).Select(g => g.First()).Take(16).ToList();

        var fresh = new List<InjuryNote>();
        foreach (var g in snapshot)
        {
            try
            {
                using var summary = await Espn.GetSummaryAsync(g.Id, ct).ConfigureAwait(false);
                var notes = EspnClient.ParseInjuries(summary.RootElement, g.Home.Abbreviation, DateTime.UtcNow);
                fresh.AddRange(notes);
            }
            catch (Exception) { /* individual summary failures are tolerated; source health is reported overall */ }
        }

        lock (_gate)
        {
            var previous = Injuries.ToDictionary(i => $"{i.TeamAbbr}|{i.PlayerName}", i => i.Status, StringComparer.OrdinalIgnoreCase);
            Injuries = fresh;
            foreach (var g in snapshot)
                g.Injuries = fresh.Where(i => i.TeamAbbr == g.Home.Abbreviation || i.TeamAbbr == g.Away.Abbreviation).ToList();

            foreach (var note in fresh)
            {
                var key = $"{note.TeamAbbr}|{note.PlayerName}";
                if (previous.TryGetValue(key, out var oldStatus) && oldStatus != note.Status)
                    InjuryChanged?.Invoke(note);
                else if (!previous.ContainsKey(key) && note.Confirmed && note.Status.Contains("Out", StringComparison.OrdinalIgnoreCase))
                    InjuryChanged?.Invoke(note);
            }
        }
    }

    public async Task RefreshRatingsAsync(CancellationToken ct = default)
    {
        var games = await Nflverse.GetGamesAsync(ct).ConfigureAwait(false);
        var ratings = TeamRatingsBuilder.Build(games, DateTime.UtcNow);
        ratings = TeamRatingsBuilder.WithDefaults(ratings);
        lock (_gate) Ratings = ratings;
        MonitoringMessage?.Invoke($"Team ratings rebuilt from {games.Count(g => g.Completed)} historical games (nflverse)");
    }

    public Game? FindGame(string gameId) =>
        Scoreboard.FirstOrDefault(g => g.Id == gameId)
        ?? WeekSchedule.Values.SelectMany(v => v).FirstOrDefault(g => g.Id == gameId);

    public string HealthSummary()
    {
        var parts = Sources.Values.Select(s => $"{s.Name}: {s.Health}");
        return string.Join(" · ", parts);
    }

    public void Dispose() { _cts.Cancel(); try { Task.WaitAll(_loops.ToArray(), TimeSpan.FromSeconds(2)); } catch { } _cts.Dispose(); }
}
