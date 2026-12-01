namespace TuckerAI.Core;

/// <summary>
/// Tucker's notification personality. Rules decide what is worth interrupting the user;
/// cooldowns and deduplication prevent spam. The user's alert preference is respected:
/// Critical only / Important and critical / All updates / Quiet / Disabled.
/// Every message is built from verified app data - never fabricated.
/// </summary>
public sealed class TuckerNotifier
{
    public enum AlertPreference { Disabled, Quiet, CriticalOnly, ImportantAndCritical, AllUpdates }

    private readonly DataHub _hub;
    private readonly Database _db;
    private readonly Dictionary<string, DateTime> _lastSent = new();
    private readonly object _gate = new();

    public AlertPreference Preference { get; set; } = AlertPreference.ImportantAndCritical;
    public int CooldownMinutes { get; set; } = 30;

    public event Action<NotificationItem>? NotificationRaised;
    public event Action<NotificationItem>? TuckerAppeared;

    public TuckerNotifier(DataHub hub, Database db) { _hub = hub; _db = db; }

    /// <summary>Injury status change: priority by player position and severity.</summary>
    public void OnInjuryChanged(InjuryNote note)
    {
        var pos = note.Position?.ToUpperInvariant() ?? "";
        bool qb = pos == "QB";
        bool ruledOut = note.Status.Contains("Out", StringComparison.OrdinalIgnoreCase) || note.Status.Contains("IR", StringComparison.OrdinalIgnoreCase);
        int priority = (qb && ruledOut) ? 2 : (ruledOut || qb ? 1 : 0);

        var item = new NotificationItem
        {
            Utc = DateTime.UtcNow,
            Kind = "Injury",
            Priority = priority,
            Title = $"{note.PlayerName} ({note.TeamAbbr}) - {note.Status}",
            Body = $"Hey, just popping in. {note.PlayerName} has been listed as {note.Status} ({note.Source}). " +
                   "Affected projections and simulations should be rerun - open the Game Center and Tucker will show you what changed.",
            PayloadId = note.TeamAbbr
        };
        Raise(item, minPriorityToAlert: 2);
    }

    /// <summary>Live or pregame opportunity detection (already verified by the scanner).</summary>
    public void OnOpportunity(OpportunityItem item)
    {
        if (item.Classification != "Strong Candidate") return;
        var note = new NotificationItem
        {
            Utc = DateTime.UtcNow,
            Kind = "Opportunity",
            Priority = 1,
            Title = $"Potential opportunity: {item.Selection}",
            Body = $"Hey! I've spotted something worth looking at. My projection has {item.PlayerOrTeam} " +
                   $"at about {item.ModelProb:P0} while the market price implies {item.MarketImpliedProb:P0}. " +
                   "This is an estimate, not a guarantee - want to see the full analysis?",
            PayloadId = item.Game
        };
        Raise(note, minPriorityToAlert: 1);
    }

    public void OnSimulationCompleted(SimResult sim, SimResult? previous)
    {
        var note = new NotificationItem
        {
            Utc = DateTime.UtcNow,
            Kind = "Simulation",
            Priority = 0,
            Title = $"Simulation finished: {sim.Matchup}",
            Body = previous is null
                ? $"Your simulation finished: {sim.Count:N0} trials. Estimated win probability: {sim.HomeWinProb:P0} for {sim.Matchup}."
                : $"Your updated simulation is finished. The estimated probability changed from {previous.HomeWinProb:P0} to {sim.HomeWinProb:P0}.",
            PayloadId = sim.GameId
        };
        Raise(note, minPriorityToAlert: 0);
    }

    public void OnNoBet(string context)
    {
        var note = new NotificationItem
        {
            Utc = DateTime.UtcNow,
            Kind = "Info",
            Priority = 0,
            Title = "No convincing opportunity right now",
            Body = $"I checked the available markets, but I don't see a convincing opportunity right now ({context}). I'd rather wait than force a pick.",
            PayloadId = ""
        };
        Raise(note, minPriorityToAlert: 0);
    }

    public void OnMonitoring(string message)
    {
        Raise(new NotificationItem { Utc = DateTime.UtcNow, Kind = "Info", Priority = 0, Title = "Monitoring", Body = message, PayloadId = "" }, minPriorityToAlert: 0);
    }

    private void Raise(NotificationItem item, int minPriorityToAlert)
    {
        if (Preference == AlertPreference.Disabled) return;
        if (Preference == AlertPreference.Quiet) { _db.AddNotification(item); return; }

        bool alertable = Preference == AlertPreference.AllUpdates
            ? true
            : Preference == AlertPreference.CriticalOnly ? item.Priority >= 2 : item.Priority >= minPriorityToAlert;

        var key = $"{item.Kind}|{item.Title}";
        lock (_gate)
        {
            if (_lastSent.TryGetValue(key, out var last) && (DateTime.UtcNow - last).TotalMinutes < CooldownMinutes)
            {
                _db.AddNotification(item);
                return;
            }
            _lastSent[key] = DateTime.UtcNow;
        }

        _db.AddNotification(item);
        NotificationRaised?.Invoke(item);
        if (alertable) TuckerAppeared?.Invoke(item);
    }

    public static string DescribePreference(AlertPreference p) => p switch
    {
        AlertPreference.Disabled => "Disabled - no notifications",
        AlertPreference.Quiet => "Quiet mode - history only, no popups",
        AlertPreference.CriticalOnly => "Critical only",
        AlertPreference.ImportantAndCritical => "Important and critical",
        _ => "All updates"
    };
}
