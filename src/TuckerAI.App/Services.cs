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
}
