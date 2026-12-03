using System.Text.Json.Serialization;

namespace TuckerAI.Core;

public enum GameStatus { Scheduled, InProgress, Final, Postponed, Canceled }

public sealed class TeamInfo
{
    public string Id = "";
    public string Name = "";
    public string Abbreviation = "";
    public string LogoUrl = "";
    public string Record = "";
}

public sealed class InjuryNote
{
    public string PlayerName = "";
    public string TeamAbbr = "";
    public string Position = "";
    public string Status = "";          // as reported: Out / Doubtful / Questionable / IR / ...
    public string Source = "";
    public DateTime SeenUtc;
    public bool Confirmed;              // true only for official/verified designations
}

public sealed class Game
{
    public string Id = "";
    public DateTime StartTimeUtc;
    public GameStatus Status;
    public TeamInfo Home = new();
    public TeamInfo Away = new();
    public int HomeScore;
    public int AwayScore;
    public string Quarter = "";
    public string Clock = "";
    public string PossessionAbbr = "";
    public string Venue = "";
    public string Weather = "";
    public string Source = "";
    public List<InjuryNote> Injuries = new();

    [JsonIgnore] public bool IsLive => Status == GameStatus.InProgress;
    [JsonIgnore] public bool IsFinished => Status == GameStatus.Final;
    [JsonIgnore] public string MatchupLabel => $"{Away.Abbreviation} @ {Home.Abbreviation}";
    [JsonIgnore] public int TotalPoints => HomeScore + AwayScore;
    [JsonIgnore] public string ScoreLine => IsFinished || IsLive ? $"{AwayScore} - {HomeScore}" : "vs";
    [JsonIgnore] public string StatusLine => IsLive ? $"{Quarter} {Clock}".Trim() : Status.ToString();
    [JsonIgnore] public string KickoffLine => StartTimeUtc == default ? "kickoff time unavailable" :
        StartTimeUtc.ToLocalTime().ToString("ddd MMM d, h:mm tt");
    [JsonIgnore] public string HomeTeamLine => string.IsNullOrEmpty(Home.Name) ? Home.Abbreviation : Home.Name;
    [JsonIgnore] public string AwayTeamLine => string.IsNullOrEmpty(Away.Name) ? Away.Abbreviation : Away.Name;
}

public sealed class PlayerProfile
{
    public string Id = "";
    public string Name = "";
    public string Position = "";
    public string TeamAbbr = "";
    public string HeadshotUrl = "";
    public int Number;

    [System.Text.Json.Serialization.JsonIgnore]
    public string NumberLine => Number > 0 ? $"#{Number}" : "";
}

public sealed class PlayerGameLine
{
    public DateTime DateUtc;
    public string OppAbbr = "";
    public bool Home;
    public int PassYds, PassTd, Ints, PassAtt;
    public int RushYds, RushTd, RushAtt;
    public int Rec, RecYds, RecTd, Targets;
}

public sealed class NewsItem
{
    public string Title = "";
    public string Summary = "";
    public string Source = "";
    public string Url = "";
    public DateTime PublishedUtc;
    public string Category = "News";        // News / Injury / Lineup / Analysis / Market
    public string Reliability = "Source feed";  // classification shown to the user
    public int Importance;                  // 0-3 computed by importance ranking

    [System.Text.Json.Serialization.JsonIgnore]
    public string AttributionLine => $"{Source} · {TimeLine} · {Reliability}" + (Url.Length > 0 ? $" · {Url}" : "");

    [System.Text.Json.Serialization.JsonIgnore]
    public string TimeLine => PublishedUtc == default ? "time unavailable" : PublishedUtc.ToLocalTime().ToString("MMM d, HH:mm");
    [System.Text.Json.Serialization.JsonIgnore]
    public string ImportanceLine => Importance switch
    {
        3 => "HIGH PRIORITY",
        2 => "Important",
        1 => "Notable",
        _ => "Feed item"
    };
}

public sealed class KalshiMarket
{
    public string Ticker = "";
    public string EventTicker = "";
    public string Title = "";
    public string YesBid = "";
    public string YesAsk = "";
    public string NoBid = "";
    public string NoAsk = "";
    public string LastPrice = "";
    public string Volume = "";
    public string OpenInterest = "";
    public string Status = "";
    public DateTime? CloseTimeUtc;
    public string RulesPrimary = "";

    public double MidYes => (Parse(YesBid) + Parse(YesAsk)) / 200.0;
    public double SpreadCents => Parse(YesAsk) - Parse(YesBid);
    public long VolumeLong => (long)Parse(Volume);
    public long OpenInterestLong => (long)Parse(OpenInterest);

    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayLine => $"YES bid/ask {YesBid}/{YesAsk}c - spread {SpreadCents:F0}c - vol {VolumeLong:N0} - {Status}";
    [System.Text.Json.Serialization.JsonIgnore]
    public string CloseLine => CloseTimeUtc is null ? "closing time unavailable" : $"closes {CloseTimeUtc.Value.ToLocalTime():MMM d, h:mm tt}";

    private static double Parse(string? s) => double.TryParse(s, out var d) ? d : 0;
}

public sealed class TeamRating
{
    public string Abbr = "";
    public double OffPts;        // rolling average points scored
    public double DefPts;        // rolling average points allowed
    public double PacePlays = 63;
    public double PassRate = 0.575;
    public int GamesUsed;
    public string SampleNote => GamesUsed >= 6 ? "Sufficient sample" : "Small sample - wide uncertainty";

    public static TeamRating LeagueDefault => new() { OffPts = 22.5, DefPts = 22.5, GamesUsed = 0 };
}

/// <summary>Usage inputs for one player. Shares are fractions of team pass attempts / rush attempts.</summary>
public sealed class PlayerModelInput
{
    public string Name = "";
    public string Position = "";
    public string TeamAbbr = "";
    public double TargetShare;     // of team pass attempts (targets per dropback, usually < 0.3)
    public double CatchRate = 0.63;
    public double CarryShare;      // of team rush attempts
    public double QbAttemptShare = 1.0; // 1.0 = clear starter, 0.55 = splitting time
    public double YardsPerTarget = 12.5;
    public double YardsPerCarry = 4.3;
    public double YardsPerAttempt = 7.0;
    public bool IsStarter = true;
}

public sealed class WhatIfScenario
{
    public bool QbOutHome, QbOutAway;
    public bool Rb1OutHome, Rb1OutAway;
    public bool Wr1OutHome, Wr1OutAway;
    public bool OlInjuryHome, OlInjuryAway;
    public bool WeatherWorse;      // heavy wind/precip
    public bool SlowPace;
    public bool HomeTrailingScript; // home team plays from behind (more passing)
    public bool IsHypothetical => true;
}

public sealed class SimulationInput
{
    public Game Game = new();
    public Dictionary<string, TeamRating> Ratings = new();
    public List<PlayerModelInput> HomePlayers = new();
    public List<PlayerModelInput> AwayPlayers = new();
    public WhatIfScenario WhatIf = new();
    public int WindMph;
    public bool Precipitation;
    public long Seed;
    public int Count = 25000;
    public string ScenarioLabel = "Pregame baseline";
}

public sealed class PlayerSimResult
{
    public string Name = "";
    public string TeamAbbr = "";
    public string Position = "";
    public Dictionary<string, double[]> Histograms = new(); // bin width 5 (yards) or 1 (receptions)
    public double AnytimeTdProb;

    [System.Text.Json.Serialization.JsonIgnore]
    public string NameLine => $"{Name} ({Position}, {TeamAbbr})";

    [System.Text.Json.Serialization.JsonIgnore]
    public string ProjectionLine
    {
        get
        {
            var parts = new List<string>();
            var (m, _, p50, _, _) = Stats("PassYds");
            if (!double.IsNaN(m) && m > 10) parts.Add($"pass {m:F0} yds (P50 {p50:F0})");
            (m, _, p50, _, _) = Stats("RushYds");
            if (!double.IsNaN(m) && m > 8) parts.Add($"rush {m:F0} yds (P50 {p50:F0})");
            (m, _, p50, _, _) = Stats("RecYds");
            if (!double.IsNaN(m) && m > 8) parts.Add($"rec {m:F0} yds (P50 {p50:F0})");
            var (_, _, rp50, _, _) = Stats("Rec");
            if (!double.IsNaN(rp50) && rp50 > 1.5) parts.Add($"{rp50:F0} rec");
            parts.Add($"anytime TD {AnytimeTdProb:P0}");
            return string.Join(" · ", parts);
        }
    }

    public const int YardsBins = 80;     // 0..400 yards, width 5
    public const int RecBins = 25;       // 0..24 receptions, width 1
    public const int YardsBinWidth = 5;
    public const int RecBinWidth = 1;

    public double OverProb(string category, double threshold)
    {
        if (!Histograms.TryGetValue(category, out var h) || h.Length == 0) return double.NaN;
        int width = category == "Rec" ? RecBinWidth : YardsBinWidth;
        double total = 0, over = 0;
        for (int i = 0; i < h.Length; i++)
        {
            total += h[i];
            if (i * width > threshold) over += h[i];   // strictly above the threshold
        }
        return total <= 0 ? double.NaN : over / total;
    }

    public (double mean, double sd, double p50, double p10, double p90) Stats(string category)
    {
        if (!Histograms.TryGetValue(category, out var h) || h.Length == 0) return (double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);
        int width = category == "Rec" ? RecBinWidth : YardsBinWidth;
        double total = 0, sum = 0;
        for (int i = 0; i < h.Length; i++) { total += h[i]; sum += h[i] * (i * width + width / 2.0); }
        if (total <= 0) return (0, 0, 0, 0, 0);
        double mean = sum / total;
        double var = 0;
        for (int i = 0; i < h.Length; i++) var += h[i] * Math.Pow(i * width + width / 2.0 - mean, 2);
        double sd = Math.Sqrt(var / total);
        double acc = 0, p10 = 0, p50 = 0, p90 = 0;
        for (int i = 0; i < h.Length; i++)
        {
            acc += h[i] / total;
            if (p10 == 0 && acc >= 0.10) p10 = i * width;
            if (p50 == 0 && acc >= 0.50) p50 = i * width;
            if (p90 == 0 && acc >= 0.90) p90 = i * width;
        }
        return (mean, sd, p50, p10, p90);
    }
}

public sealed class SimResult
{
    public string GameId = "";
    public string Matchup = "";
    public double HomeWinProb, AwayWinProb;
    public double ExpectedHome, ExpectedAway;
    public double MedianHome, MedianAway;
    public double TotalMean;
    public double HomeCoverMinus3Prob;      // P(home wins by 3+)
    public double TotalOver44Prob;
    public List<PlayerSimResult> Players = new();
    public int Count;
    public long Seed;
    public long DurationMs;
    public string ModelVersion = "";
    public DateTime TimestampUtc;
    public string ScenarioLabel = "";
    public string Assumptions = "";
}

public enum PredictionStatus { Open, Settled }

public sealed class Prediction
{
    public long Id;
    public DateTime CreatedUtc;
    public string GameId = "";
    public string Matchup = "";
    public string Market = "Moneyline";      // Moneyline / Player prop
    public string Selection = "";
    public double ModelProb;
    public double MarketPriceCents;          // 0 when no market price was available
    public long SimCount;
    public long Seed;
    public string ModelVersion = "";
    public string DataSources = "";
    public string Assumptions = "";
    public string Reason = "";
    public long ParentId;                    // prediction version history: 0 = original
    public string ChangeReason = "";
    public PredictionStatus Status = PredictionStatus.Open;
    public int Outcome;                      // 0 unknown, 1 correct, 2 incorrect
    public DateTime? SettledUtc;
    public double EdgeCents;
    public double EvPer100;
    public bool IsHypothetical;

    [System.Text.Json.Serialization.JsonIgnore]
    public string CreatedLine => CreatedUtc.ToLocalTime().ToString("MMM d, HH:mm");
    [System.Text.Json.Serialization.JsonIgnore]
    public string ModelProbPct => ModelProb.ToString("P0");
    [System.Text.Json.Serialization.JsonIgnore]
    public string SimCountLine => SimCount.ToString("N0");
    [System.Text.Json.Serialization.JsonIgnore]
    public string StatusLine => Status switch
    {
        PredictionStatus.Settled when Outcome == 1 => "Settled: correct",
        PredictionStatus.Settled => "Settled: incorrect",
        _ => "Open (not yet settled)"
    };
    [System.Text.Json.Serialization.JsonIgnore]
    public string MarketLine => MarketPriceCents > 0 ? $"{MarketPriceCents:F0}c" : "no verified price";
    [System.Text.Json.Serialization.JsonIgnore]
    public string VersionLine => ParentId == 0 ? "original prediction" : $"update #{ParentId}: {ChangeReason}";
    [System.Text.Json.Serialization.JsonIgnore]
    public string SummaryLine => $"Model {ModelProbPct} | market {MarketLine} | {SimCountLine} trials | {ModelVersion}";
}

public sealed class SourceStatus
{
    public string Name = "";
    public string Url = "";
    public string Health = "Waiting";        // OK / Degraded / Failed / Waiting / Disabled
    public DateTime? LastAttemptUtc;
    public DateTime? LastSuccessUtc;
    public string? LastError;
    public int RefreshSeconds;
    public bool Stale(int nowMinutes) => LastSuccessUtc is null || (DateTime.UtcNow - LastSuccessUtc.Value).TotalMinutes > nowMinutes;
    public string StatusText => LastError is null ? Health : $"{Health}: {LastError}";
}

public sealed class OpportunityItem
{
    public string Game = "";
    public string Market = "";
    public string Selection = "";
    public double ModelProb;
    public double MarketImpliedProb;
    public double EdgeCents;                 // model prob minus implied prob, in price points
    public double EvPer100;                  // expected value per $100 risked
    public string Classification = "No Bet"; // Strong Candidate / Worth Investigating / No Bet
    public List<string> EvidenceFor = new();
    public List<string> EvidenceAgainst = new();
    public string BiggestRisk = "";
    public string Why = "";
    public double LiquidityVolume;
    public bool Live;
    public string PlayerOrTeam = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public string ComparisonLine => MarketImpliedProb <= 0
        ? $"Model {ModelProb:P0} - no verified market price, so no edge is claimed"
        : $"Model {ModelProb:P0} vs market-implied {MarketImpliedProb:P0} - estimated EV: {EvPer100:F1}c per contract, volume {LiquidityVolume:N0}";
    [System.Text.Json.Serialization.JsonIgnore]
    public string EvidenceForLine => EvidenceFor.Count == 0 ? "" : "For: " + string.Join(" · ", EvidenceFor);
    [System.Text.Json.Serialization.JsonIgnore]
    public string EvidenceAgainstLine => EvidenceAgainst.Count == 0 ? "" : "Against: " + string.Join(" · ", EvidenceAgainst);
    [System.Text.Json.Serialization.JsonIgnore]
    public string RiskLine => BiggestRisk.Length == 0 ? "" : "Biggest risk: " + BiggestRisk;
}

public sealed class NotificationItem
{
    public DateTime Utc;
    public string Title = "";
    public string Body = "";
    public string Kind = "Info";             // Injury / Opportunity / Simulation / News / Info
    public int Priority;                     // 0 info, 1 important, 2 critical
    public string PayloadId = "";            // e.g. game id for deep navigation
}
