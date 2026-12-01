using TuckerAI.Core;
using Xunit;

namespace TuckerAI.Tests;

public class DatabaseTests : IDisposable
{
    private readonly Database _db;

    public DatabaseTests()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tucker-test-{Guid.NewGuid():N}.db");
        _db = new Database(path);
    }

    [Fact]
    public void Settings_roundtrip()
    {
        _db.SetSetting("sounds", "off");
        Assert.Equal("off", _db.GetSetting("sounds"));
        Assert.Equal("default", _db.GetSetting("missing", "default"));
    }

    [Fact]
    public void Prediction_roundtrip_and_settlement()
    {
        var p = new Prediction
        {
            CreatedUtc = DateTime.UtcNow,
            GameId = "g1",
            Matchup = "KC @ BUF",
            Market = "Moneyline",
            Selection = "YES: KC wins",
            ModelProb = 0.58,
            MarketPriceCents = 52,
            SimCount = 25000,
            Seed = 12345,
            ModelVersion = MonteCarloEngine.ModelVersion,
            DataSources = "ESPN public API, nflverse",
            Assumptions = "test assumptions",
            Reason = "test"
        };
        long id = _db.SavePrediction(p);
        Assert.True(id > 0);

        var all = _db.GetPredictions();
        Assert.Single(all);
        var saved = all[0];
        Assert.Equal(0.58, saved.ModelProb, precision: 6);
        Assert.Equal(PredictionStatus.Open, saved.Status);
        Assert.Equal(0, saved.Outcome);

        _db.SettlePrediction(id, correct: true);
        var settled = _db.GetPredictions().Single();
        Assert.Equal(PredictionStatus.Settled, settled.Status);
        Assert.Equal(1, settled.Outcome);
        Assert.NotNull(settled.SettledUtc);
    }

    [Fact]
    public void ClearCache_preserves_prediction_history()
    {
        _db.SavePrediction(new Prediction { CreatedUtc = DateTime.UtcNow, GameId = "g", Matchup = "m", Market = "Moneyline", Selection = "s", ModelProb = 0.5, ModelVersion = "x", DataSources = "", Assumptions = "", Reason = "" });
        _db.SaveSimResult(new SimResult { GameId = "g", Count = 1000, Seed = 1 });
        _db.ClearCache();
        Assert.Single(_db.GetPredictions());
    }

    [Fact]
    public void Notifications_stored_and_readable()
    {
        _db.AddNotification(new NotificationItem { Utc = DateTime.UtcNow, Title = "T1", Body = "B1", Kind = "Injury", Priority = 2, PayloadId = "p1" });
        var items = _db.GetNotifications();
        Assert.Single(items);
        Assert.Equal("T1", items[0].Title);
        Assert.Equal(2, items[0].Priority);
    }

    public void Dispose() => _db.Dispose();
}
