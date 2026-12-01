using System.Xml.Linq;

namespace TuckerAI.Core;

/// <summary>
/// NFL news from public RSS feeds. Free, public, attributed. Every item keeps its
/// source, link and timestamp. Importance ranking decides what may ever trigger a
/// notification - a random post never becomes a prediction event.
/// </summary>
public sealed class NewsService
{
    public static readonly (string Name, string Url)[] Feeds =
    {
        ("ESPN NFL", "https://www.espn.com/espn/rss/nfl/news"),
        ("ProFootballTalk", "https://profootballtalk.nbcsports.com/feed/"),
        ("Yahoo NFL", "https://sports.yahoo.com/nfl/rss")
    };

    public async Task<List<NewsItem>> FetchAllAsync(CancellationToken ct = default)
    {
        var items = new List<NewsItem>();
        foreach (var feed in Feeds)
        {
            try
            {
                var xml = await Net.GetStringAsync(feed.Url, ct, timeoutSec: 15).ConfigureAwait(false);
                items.AddRange(ParseRss(xml, feed.Name));
            }
            catch (Exception)
            {
                // Feed unavailable: skip it; DataHub reports the source as degraded.
            }
        }
        foreach (var i in items) { Classify(i); }
        return items.OrderByDescending(i => i.Importance).ThenByDescending(i => i.PublishedUtc).Take(120).ToList();
    }

    public static List<NewsItem> ParseRss(string xml, string sourceName)
    {
        var items = new List<NewsItem>();
        XDocument doc;
        try { doc = XDocument.Parse(xml); } catch { return items; }
        var root = doc.Root;
        if (root == null) return items;
        XNamespace ns = root.Name.NamespaceName ?? "";

        foreach (var item in root.Descendants(ns + "item"))
        {
            var n = new NewsItem
            {
                Title = Clean((string?)item.Element(ns + "title")),
                Summary = Clean((string?)item.Element(ns + "description")),
                Url = (string?)item.Element(ns + "link") ?? "",
                Source = sourceName
            };
            if (DateTime.TryParse((string?)item.Element(ns + "pubDate"), out var pub))
                n.PublishedUtc = pub.ToUniversalTime();
            if (n.Title.Length > 0) items.Add(n);
        }

        // RDF/Atom fallback (some feeds)
        if (items.Count == 0)
        {
            foreach (var item in root.Descendants(ns + "reader").Concat(root.Descendants(ns + "entry")))
            {
                var n = new NewsItem
                {
                    Title = Clean((string?)item.Element(ns + "title")),
                    Summary = Clean((string?)item.Element(ns + "description")),
                    Url = (string?)item.Element(ns + "link") ?? "",
                    Source = sourceName
                };
                if (n.Title.Length > 0) items.Add(n);
            }
        }
        return items;
    }

    private static string Clean(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var span = s.AsSpan();
        // strip html tags crudely
        var sb = new System.Text.StringBuilder();
        bool inTag = false;
        foreach (var c in s)
        {
            if (c == '<') inTag = true;
            else if (c == '>') inTag = false;
            else if (!inTag) sb.Append(c);
        }
        var text = sb.ToString();
        return text.Length > 320 ? text[..320] + "..." : text;
    }

    /// <summary>Importance ranking. Only scores >= 2 are ever eligible for notifications.</summary>
    public static void Classify(NewsItem item)
    {
        var text = $"{item.Title} {item.Summary}".ToLowerInvariant();
        int score = 0;
        string category = "News";

        if (Contains(text, "ruled out", "placed on ir", "downgraded", "doubtful", "will not play", "out for season", "torn acl", "torn achilles", "fracture", "surgery"))
        { score = 3; category = "Injury"; }
        else if (Contains(text, "questionable", "injury", "injured", "limited practice", "did not practice", "concussion", "ankle", "knee", "hamstring", "shoulder", "inactive"))
        { score = 2; category = "Injury"; }
        else if (Contains(text, "starting lineup", "named the starter", "will start", "depth chart", "returning to practice", "full practice", "activated"))
        { score = 2; category = "Lineup"; }
        else if (Contains(text, "traded", "signs", "signing", "contract", "waived", "release", "suspended"))
        { score = 1; category = "News"; }
        else if (Contains(text, "odds", "line moves", "spread", "kalshi", "market"))
        { score = 1; category = "Market"; }
        else if (Contains(text, "power rankings", "preview", "takeaways", "analysis", "report card"))
        { score = 0; category = "Analysis"; }

        item.Importance = score;
        item.Category = category;
        item.Reliability = "Published feed (unverified until confirmed by official designation)";
    }

    private static bool Contains(string text, params string[] keys) => keys.Any(k => text.Contains(k, StringComparison.Ordinal));
}
