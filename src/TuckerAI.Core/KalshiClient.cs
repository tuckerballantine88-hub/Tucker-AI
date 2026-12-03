using System.Text.Json;

namespace TuckerAI.Core;

/// <summary>
/// Kalshi public market data (read-only). Uses Kalshi's documented public REST API.
/// No account, no credentials, no order placement - ever. If the API is unavailable or
/// restricted, callers surface an honest data-source status instead of showing fake prices.
/// Prices are in cents (YES 0-100).
/// </summary>
public sealed class KalshiClient
{
    public const string BaseUrl = "https://api.elections.kalshi.com/trade-api/v2";

    // NFL-related public series. Player-prop and game markets when listed.
    public static readonly string[] NflSeries = { "KXNFLGAME", "KXNFLPLAY", "KXNFLOPT" };

    public async Task<List<KalshiMarket>> GetNflMarketsAsync(CancellationToken ct = default)
    {
        var all = new List<KalshiMarket>();

        // 1) The documented NFL series, when Kalshi lists them.
        foreach (var series in NflSeries)
        {
            try
            {
                var url = $"{BaseUrl}/markets?series_ticker={series}&status=open&limit=200";
                using var doc = await Net.GetJsonAsync(url, ct).ConfigureAwait(false);
                foreach (var m in Json.Array(doc.RootElement, "markets").EnumerateArray())
                    all.Add(ParseMarket(m));
            }
            catch (Exception)
            {
                // A series with no open markets or restricted access: keep going.
            }
        }

        // 2) Otherwise scan the open markets and keep the NFL ones. This also
        //    covers new series names Kalshi introduces without warning.
        if (all.Count == 0)
        {
            try
            {
                string? cursor = null;
                for (int page = 0; page < 5; page++)
                {
                    var url = $"{BaseUrl}/markets?status=open&limit=200"
                              + (string.IsNullOrEmpty(cursor) ? "" : $"&cursor={Uri.EscapeDataString(cursor)}");
                    using var doc = await Net.GetJsonAsync(url, ct).ConfigureAwait(false);

                    foreach (var m in Json.Array(doc.RootElement, "markets").EnumerateArray())
                    {
                        var market = ParseMarket(m);
                        var text = (market.Ticker + " " + market.Title).ToUpperInvariant();
                        if (text.Contains("NFL") || text.Contains("KXNFL")) all.Add(market);
                    }

                    cursor = Json.S(doc.RootElement, "cursor");
                    if (string.IsNullOrEmpty(cursor)) break;
                }
            }
            catch (Exception)
            {
                // Public market data may require a signed request: the page reports
                // that honestly instead of showing invented prices.
            }
        }

        return all.GroupBy(m => m.Ticker).Select(g => g.First()).ToList();
    }

    public static KalshiMarket ParseMarket(JsonElement m) => new()
    {
        Ticker = Json.S(m, "ticker"),
        EventTicker = Json.S(m, "event_ticker"),
        Title = Json.S(m, "title"),
        YesBid = Json.S(m, "yes_bid"),
        YesAsk = Json.S(m, "yes_ask"),
        NoBid = Json.S(m, "no_bid"),
        NoAsk = Json.S(m, "no_ask"),
        LastPrice = Json.S(m, "last_price"),
        Volume = Json.S(m, "volume"),
        OpenInterest = Json.S(m, "open_interest"),
        Status = Json.S(m, "status"),
        CloseTimeUtc = Json.Date(m, "close_time"),
        RulesPrimary = Json.S(m, "rules_primary")
    };

    /// <summary>
    /// Heuristic matching of a Kalshi game market to an NFL game by team abbreviations in the ticker
    /// (e.g. KXNFLGAME-25SEP07-BUF-NYJ). Only team-vs-team moneyline-style contracts are matched;
    /// a player prop is matched by team only. Documented approximation, never silently exact.
    /// </summary>
    public static bool TickerMentionsGame(string ticker, Game game)
    {
        if (string.IsNullOrEmpty(ticker)) return false;
        bool hasHome = ticker.Contains(game.Home.Abbreviation, StringComparison.OrdinalIgnoreCase);
        bool hasAway = ticker.Contains(game.Away.Abbreviation, StringComparison.OrdinalIgnoreCase);
        return hasHome && hasAway;
    }

    public static bool TickerMentionsTeam(string ticker, string abbr)
        => !string.IsNullOrEmpty(ticker) && ticker.Contains(abbr, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Market math: implied probability, fees, expected value, edge classification.
/// Kalshi charges a trading fee on each trade, roughly 7% of P*(1-P) per contract
/// (rounded up). Fees are estimates here and shown as estimates.
/// </summary>
public static class MarketMath
{
    public const double KalshiFeeRate = 0.07;

    /// <summary>Estimated fee in cents for one YES contract bought at priceCents.</summary>
    public static double FeeCents(double priceCents)
    {
        double p = Math.Clamp(priceCents / 100.0, 0, 1);
        return Math.Ceiling(KalshiFeeRate * 100 * p * (1 - p));
    }

    public static double ImpliedProb(double priceCents) => Math.Clamp(priceCents / 100.0, 0, 1);

    /// <summary>Expected value per YES contract (cents). Negative means the price offers no value.</summary>
    public static double EvYesCents(double modelProb, double priceCents)
    {
        double fee = FeeCents(priceCents);
        double cost = priceCents + fee;
        double payout = 100 - fee;                    // settlement pays 100, fee charged on the trade
        return modelProb * (payout - cost) - (1 - modelProb) * cost;
    }

    /// <summary>Edge in price points: model probability minus market-implied probability (x100).</summary>
    public static double EdgeCents(double modelProb, double priceCents)
        => modelProb * 100 - priceCents;

    /// <summary>Conservative fractional Kelly stake suggestion (never a command; can be disabled).</summary>
    public static double KellyFractionOfBankroll(double modelProb, double priceCents, double fraction = 0.25)
    {
        double b = (100 - priceCents) / Math.Max(priceCents, 1);
        double p = modelProb;
        double q = 1 - p;
        double kelly = (p * b - q) / b;
        return Math.Max(0, kelly * fraction);
    }

    /// <summary>
    /// Classification for Tucker's Top Picks. Research labels only - never guarantees.
    /// Requires a verified executable price (ask) and liquidity to qualify above "No Bet".
    /// </summary>
    public static string Classify(double modelProb, double priceCents, double spreadCents, long volume, bool live)
    {
        if (priceCents <= 0 || double.IsNaN(modelProb)) return "No Bet";
        double edge = EdgeCents(modelProb, priceCents);
        double ev = EvYesCents(modelProb, priceCents);
        if (spreadCents > 6) return "No Bet";                       // wide spread: not executable
        if (volume < 100) return "No Bet";                          // illiquid
        if (ev > 8 && edge > 6 && (live || spreadCents <= 4)) return "Strong Candidate";
        if (ev > 0 && edge > 2) return "Worth Investigating";
        return "No Bet";
    }
}
