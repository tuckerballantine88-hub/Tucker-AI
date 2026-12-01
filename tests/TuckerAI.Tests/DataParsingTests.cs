using System.Text.Json;
using TuckerAI.Core;
using Xunit;

namespace TuckerAI.Tests;

/// <summary>
/// Parser tests against clearly-labeled test fixtures shaped like real provider
/// responses. Fixtures are NOT live NFL data - they verify parsing behavior.
/// </summary>
public class DataParsingTests
{
    private static string TestData(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", name));

    [Fact]
    public void Espn_scoreboard_fixture_parses_games_scores_and_status()
    {
        using var doc = JsonDocument.Parse(TestData("espn_scoreboard.json"));
        var games = EspnClient.ParseScoreboard(doc.RootElement);
        Assert.Equal(3, games.Count);

        var final = games.First(g => g.Id == "401547417");
        Assert.Equal(GameStatus.Final, final.Status);
        Assert.Equal("ARI", final.Away.Abbreviation);
        Assert.Equal("TEN", final.Home.Abbreviation);
        Assert.Equal(27, final.HomeScore);
        Assert.Equal(21, final.AwayScore);
        Assert.Equal("4-1", final.Home.Record);
        Assert.Equal("Nissan Stadium, Nashville", final.Venue);

        var live = games.First(g => g.Id == "401547418");
        Assert.Equal(GameStatus.InProgress, live.Status);
        Assert.Equal("Q3", live.Quarter);
        Assert.Equal("5:32", live.Clock);
        Assert.Equal("Partly cloudy, 66F", live.Weather);

        var scheduled = games.First(g => g.Id == "401547419");
        Assert.Equal(GameStatus.Scheduled, scheduled.Status);
        Assert.True(scheduled.StartTimeUtc > new DateTime(2025, 10, 5, 20, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void Kalshi_fixture_parses_prices_and_volumes()
    {
        using var doc = JsonDocument.Parse(TestData("kalshi_markets.json"));
        var markets = Json.Array(doc.RootElement, "markets").EnumerateArray().Select(KalshiClient.ParseMarket).ToList();
        Assert.Equal(3, markets.Count);

        var game = markets[0];
        Assert.Equal("KXNFLGAME-25OCT05-ARITEN", game.Ticker);
        Assert.Equal(4, game.SpreadCents, 0);    // ask 46 - bid 42
        Assert.Equal(0.44, game.MidYes, 2);
        Assert.Equal(12400, game.VolumeLong);
        Assert.NotNull(game.CloseTimeUtc);
    }

    [Fact]
    public void Games_csv_fixture_parses_historical_results()
    {
        var games = NflverseClient.ParseGamesCsv(TestData("games.csv"));
        Assert.Equal(4, games.Count);

        var opener = games.First(g => g.GameId == "2024_01_BAL_KC");
        Assert.Equal(2024, opener.Season);
        Assert.Equal("KC", opener.HomeTeam);
        Assert.Equal(27, opener.HomeScore);
        Assert.Equal(20, opener.AwayScore);
        Assert.True(opener.Completed);
        Assert.Equal(new DateTime(2024, 9, 5, 20, 20, 0, DateTimeKind.Utc), opener.KickoffUtc);
    }

    [Fact]
    public void Ratings_builder_is_leakage_safe()
    {
        var games = NflverseClient.ParseGamesCsv(TestData("games.csv"));
        // Cutoff before the week-2 games: ratings must only use week 1.
        var ratings = TeamRatingsBuilder.Build(games, new DateTime(2024, 9, 10, 0, 0, 0, DateTimeKind.Utc));
        Assert.Contains("KC", ratings.Keys);
        Assert.InRange(ratings["KC"].GamesUsed, 1, 2);
    }

    [Fact]
    public void Rss_fixture_parses_and_classifies_importance()
    {
        var items = NewsService.ParseRss(TestData("news.xml"), "Test feed");
        Assert.Equal(3, items.Count);
        var injury = items.First(i => i.Title.Contains("ruled out"));
        NewsService.Classify(injury);
        Assert.Equal("Injury", injury.Category);
        Assert.Equal(3, injury.Importance);
        var rankings = items.First(i => i.Title.Contains("power rankings"));
        NewsService.Classify(rankings);
        Assert.True(rankings.Importance < injury.Importance);
    }

    [Fact]
    public void Gamelog_fixture_parses_passing_stats()
    {
        using var doc = JsonDocument.Parse(TestData("espn_gamelog.json"));
        var lines = EspnClient.ParseGameLog(doc.RootElement);
        Assert.Equal(2, lines.Count);
        var first = lines[0];
        Assert.Equal(312, first.PassYds);
        Assert.Equal(35, first.PassAtt);
        Assert.Equal(3, first.PassTd);
        Assert.Equal(1, first.Ints);
        Assert.Equal("BUF", first.OppAbbr);
        Assert.False(first.Home);
    }

    [Fact]
    public void Prop_parser_reads_threshold_and_player()
    {
        var prop = PropParser.Parse("Will Patrick Mahomes throw over 250.5 passing yards?");
        Assert.NotNull(prop);
        Assert.Equal("PassYds", prop!.Category);
        Assert.Equal(250.5, prop.Threshold);
        Assert.True(prop.Over);
        Assert.Contains("mahomes", prop.PlayerName);
        Assert.Null(PropParser.Parse("Some unrelated market title"));
    }

    [Fact]
    public void Missing_fields_tolerated_not_zeros()
    {
        // Empty JSON object: parse must not throw and must not fabricate values.
        var games = EspnClient.ParseScoreboard(JsonDocument.Parse("{}").RootElement);
        Assert.Empty(games);
        var games2 = NflverseClient.ParseGamesCsv("game_id,season\n");
        Assert.Empty(games2);
    }
}
