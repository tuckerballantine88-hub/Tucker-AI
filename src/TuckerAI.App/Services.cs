using System.Runtime.InteropServices;
using TuckerAI.Core;

namespace TuckerAI.App;

/// <summary>
/// Original synthesized interface sounds, played asynchronously through the Win32
/// PlaySound API. Nothing here can block or freeze the window, and a missing file
/// simply means silence. (The Windows media stack is deliberately not used: it can
/// stall a desktop app before its first window is drawn.)
/// </summary>
public sealed class SoundService
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndFilename = 0x00020000;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool PlaySound(string? sound, IntPtr module, uint flags);

    public bool Enabled { get; set; } = true;
    public double Volume { get; set; } = 0.5;

    public void Play(string name)
    {
        if (!Enabled || Volume <= 0.05) return;
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", name + ".wav");
            if (!File.Exists(path)) return;
            PlaySound(path, IntPtr.Zero, SndAsync | SndFilename | SndNoDefault);
        }
        catch (Exception)
        {
            // Sound playback is decorative; never let it break the app.
        }
    }
}

/// <summary>
/// Application service container: database, data hub, notifier, brain, and the
/// orchestration that ties live data changes to automatic simulation updates
/// (prediction version history - earlier predictions are never overwritten).
/// </summary>
public static class Services
{
    public static Database Db = null!;
    public static DataHub Hub = null!;
    public static TuckerNotifier Notifier = null!;
    public static TuckerBrain Brain = null!;
    public static MonteCarloEngine Engine { get; } = new();
    public static SoundService Sounds { get; } = new();
    public static MainWindow Main = null!;

    public static bool BeginnerMode { get; set; } = true;
    public static bool ReducedMotion { get; set; }
    public static bool SuggestStakes { get; set; }

    /// <summary>Where the startup trace is written, inside the user's own profile.</summary>
    public static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TuckerAI", "startup.log");

    /// <summary>
    /// Startup trace. If the app ever stalls or fails to appear, this file says
    /// exactly how far it got - logging itself can never break the app.
    /// </summary>
    public static void Log(string message)
    {
        try
        {
            var path = LogPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (Exception) { /* diagnostics must never fail the app */ }
    }

    // Roster/usage cache: team -> players + model inputs + fetched-at
    private static readonly Dictionary<string, SimulationService.RosterData> RosterCache = new(StringComparer.OrdinalIgnoreCase);

    public static void Init()
    {
        Log("Init: opening the local database");
        Db = new Database(Database.DefaultPath());
        Log("Init: database ready at " + Database.DefaultPath());

        Hub = new DataHub(Db);
        Notifier = new TuckerNotifier(Hub, Db);
        Brain = new TuckerBrain(Hub, Db);
        Log("Init: services created");

        try
        {
            LoadSettings();
            Log("Init: settings loaded");
        }
        catch (Exception ex)
        {
            Log("Init: settings could not be read: " + ex.Message);
        }

        Hub.InjuryChanged += OnInjuryChanged;
        Hub.MonitoringMessage += m => Notifier.OnMonitoring(m);

        try
        {
            Hub.Start();
            Log("Init: monitoring started");
        }
        catch (Exception ex)
        {
            Log("Init: monitoring did not start: " + ex.Message);
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Brain.DetectOllamaAsync().ConfigureAwait(false);
                Log("Init: local AI check done");
            }
            catch (Exception ex)
            {
                Log("Init: local AI check failed: " + ex.Message);
            }
        });
    }

    public static void LoadSettings()
    {
        BeginnerMode = Db.GetSetting("beginner_mode", "1") == "1";
        Sounds.Enabled = Db.GetSetting("sounds_enabled", "1") == "1";
        Sounds.Volume = double.TryParse(Db.GetSetting("sounds_volume", "0.5"), out var v) ? v : 0.5;
        ReducedMotion = Db.GetSetting("reduced_motion", "0") == "1";
        SuggestStakes = Db.GetSetting("suggest_stakes", "0") == "1";
        Notifier.Preference = Db.GetSetting("alert_pref", nameof(TuckerNotifier.AlertPreference.ImportantAndCritical)) switch
        {
            nameof(TuckerNotifier.AlertPreference.CriticalOnly) => TuckerNotifier.AlertPreference.CriticalOnly,
            nameof(TuckerNotifier.AlertPreference.AllUpdates) => TuckerNotifier.AlertPreference.AllUpdates,
            nameof(TuckerNotifier.AlertPreference.Quiet) => TuckerNotifier.AlertPreference.Quiet,
            nameof(TuckerNotifier.AlertPreference.Disabled) => TuckerNotifier.AlertPreference.Disabled,
            _ => TuckerNotifier.AlertPreference.ImportantAndCritical
        };
        Brain.Model = Db.GetSetting("ollama_model", Brain.Model);
        Brain.OllamaUrl = Db.GetSetting("ollama_url", Brain.OllamaUrl);
    }

    /// <summary>
    /// New information arrived that could materially affect a prediction:
    /// save the notification, rerun the affected simulation automatically,
    /// record a new prediction version with the reason, and tell Tucker to pop in.
    /// </summary>
    private static void OnInjuryChanged(InjuryNote note)
    {
        Notifier.OnInjuryChanged(note);

        var game = Hub.Scoreboard.FirstOrDefault(g =>
            string.Equals(g.Home.Abbreviation, note.TeamAbbr, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(g.Away.Abbreviation, note.TeamAbbr, StringComparison.OrdinalIgnoreCase));
        if (game is null) return;

        Task.Run(async () =>
        {
            try
            {
                var old = Db.GetLatestSim(game.Id, "Pregame baseline");
                if (old is null) return;

                var input = await BuildBaselineInputAsync(game, (int)old.Count, old.Seed + 1).ConfigureAwait(false);
                var result = Engine.Run(input);
                Db.SaveSimResult(result);
                LockLatestSims(game.Id, result);

                var prior = Db.GetPredictions()
                    .Where(p => p.GameId == game.Id && p.Status == PredictionStatus.Open)
                    .OrderByDescending(p => p.Id).FirstOrDefault();

                Db.SavePrediction(new Prediction
                {
                    CreatedUtc = DateTime.UtcNow,
                    GameId = game.Id,
                    Matchup = game.MatchupLabel,
                    Market = "Moneyline",
                    Selection = $"{game.Home.Abbreviation} wins (updated)",
                    ModelProb = result.HomeWinProb,
                    MarketPriceCents = prior?.MarketPriceCents ?? 0,
                    SimCount = result.Count,
                    Seed = result.Seed,
                    ModelVersion = result.ModelVersion,
                    DataSources = "ESPN public API, nflverse",
                    Assumptions = result.Assumptions,
                    Reason = $"Updated after injury news: {note.PlayerName} ({note.TeamAbbr}) {note.Status}",
                    ParentId = prior?.Id ?? 0,
                    ChangeReason = $"{note.PlayerName} listed {note.Status} - projections and simulations rerun automatically"
                });

                Notifier.OnSimulationCompleted(result, old);
            }
            catch (Exception)
            {
                // Never let background updates crash monitoring; the source health panel shows issues.
            }
        });
    }

    private static readonly object _simLock = new();
    public static void LockLatestSims(string gameId, SimResult result)
    {
        lock (_simLock) { _latestSims[gameId] = result; }
    }

    private static readonly Dictionary<string, SimResult> _latestSims = new();
    public static SimResult? GetLatestSims(string gameId)
    {
        lock (_simLock) return _latestSims.TryGetValue(gameId, out var r) ? r : null;
    }

    public static async Task<SimulationInput> BuildBaselineInputAsync(Game game, int count, long? seed = null)
    {
        var input = await SimulationService.BuildInputAsync(Hub.Espn, game, Hub.Ratings, count, seed ?? Random.Shared.NextInt64(), RosterCache).ConfigureAwait(false);
        return input;
    }

    /// <summary>
    /// Makes sure the nearest games have a simulation, so the command center, the
    /// picks and the history always have real work to show. Each forecast is
    /// written to the prediction history with its seed, trial count and
    /// assumptions, and is never rewritten afterwards.
    /// </summary>
    public static async Task<int> EnsureSimsAsync(int maxGames = 6, int trials = 8000, CancellationToken ct = default)
    {
        int made = 0;
        try
        {
            var games = Hub.Scoreboard.Where(g => !g.IsFinished)
                .Concat(Hub.WeekSchedule.Values.SelectMany(v => v).Where(g => !g.IsFinished))
                .GroupBy(g => g.Id).Select(g => g.First())
                .OrderBy(g => g.StartTimeUtc).Take(maxGames).ToList();
            if (games.Count == 0) return 0;

            if (Hub.Ratings.Count == 0) await Hub.RefreshRatingsAsync(ct).ConfigureAwait(false);

            foreach (var game in games)
            {
                if (ct.IsCancellationRequested) break;
                if (GetLatestSims(game.Id) is not null) continue;

                var input = await BuildBaselineInputAsync(game, trials, Random.Shared.NextInt64()).ConfigureAwait(false);
                var result = await Task.Run(() => Engine.Run(input)).ConfigureAwait(false);
                LockLatestSims(game.Id, result);
                Db.SaveSimResult(result);
                SaveForecast(game, result);
                made++;
                Log($"Forecast saved: {game.MatchupLabel} (seed {result.Seed})");
            }
        }
        catch (Exception ex)
        {
            Log("EnsureSims failed: " + ex.Message);
        }
        return made;
    }

    public static SimResult? BestSelection(out Game? game)
    {
        Game? best = null;
        SimResult? bestSim = null;
        double bestScore = -1;
        foreach (var g in Hub.Scoreboard.Where(g => !g.IsFinished))
        {
            var sim = GetLatestSims(g.Id);
            if (sim is null) continue;
            double score = Math.Abs(sim.HomeWinProb - 0.5);
            if (score > bestScore) { bestScore = score; best = g; bestSim = sim; }
        }
        game = best;
        return bestSim;
    }

    /// <summary>Writes one forecast into the prediction history (never rewritten).</summary>
    public static long SaveForecast(Game game, SimResult result, double marketPriceCents = 0)
        => Db.SavePrediction(new Prediction
        {
            CreatedUtc = DateTime.UtcNow,
            GameId = game.Id,
            Matchup = game.MatchupLabel,
            Market = "Moneyline",
            Selection = $"{game.Home.Abbreviation} wins (YES)",
            ModelProb = result.HomeWinProb,
            MarketPriceCents = marketPriceCents,
            SimCount = result.Count,
            Seed = result.Seed,
            ModelVersion = result.ModelVersion,
            DataSources = "ESPN public API, nflverse games.csv",
            Assumptions = result.Assumptions,
            Reason = $"Automatic forecast before kickoff: {result.Count:N0} simulations, seed {result.Seed}.",
            EdgeCents = marketPriceCents > 0 ? MarketMath.EdgeCents(result.HomeWinProb, marketPriceCents) : 0,
            EvPer100 = marketPriceCents > 0 ? MarketMath.EvYesCents(result.HomeWinProb, marketPriceCents) : 0
        });
}
