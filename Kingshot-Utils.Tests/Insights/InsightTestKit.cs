using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Insights;

/// <summary>Catalog defaults with optional overrides, no database.</summary>
internal sealed class TestSettings : ISettings
{
    public Dictionary<string, object> Overrides { get; } = [];

    public Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default) => Task.FromResult(Current(key));

    public T Current<T>(SettingKey<T> key) => (T)(Overrides.TryGetValue(key.Key, out var v) ? v : SettingsCatalog.Find(key.Key).Default);

    public Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default) => throw new NotSupportedException();

    public Task ResetAsync(string key, string? by, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default) => throw new NotSupportedException();
}

internal sealed class FakeSiteSettings : ISiteSettingsService
{
    public SiteSettings Current { get; set; } = new();

    public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(Current);

    public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
}

internal sealed class HiddenPlayers : IInsightPrivacy
{
    public HashSet<long> Uids { get; } = [];

    public Task<bool> IsHiddenAsync(long uid, long? governorId, CancellationToken ct) => Task.FromResult(Uids.Contains(uid));
}

/// <summary>Seeds snapshot tables and builds the engine and job over the test database. "ago" is days before <see cref="Today"/>.</summary>
internal sealed class InsightKit
{
    public static readonly DateOnly Today = new(2026, 12, 7);
    public static readonly DateTimeOffset NoonToday = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset FourAm = new(2026, 12, 7, 4, 0, 0, TimeSpan.Zero);

    public IMySqlDb Db { get; }
    public TestSettings Settings { get; } = new();
    public HiddenPlayers Hidden { get; } = new();
    public InsightStore Store { get; }
    public InsightSeriesLoader Loader { get; }
    public InsightEngine Engine { get; }

    public InsightKit(IMySqlDb db, FakeTimeProvider? time = null)
    {
        Db = db;
        foreach (var t in new[] { "player_snapshots", "alliance_snapshots", "alliance_roster_days", "alliance_roster_complete", "kingdom_snapshots", "insight_baselines", "stored_resources" })
            db.ExecuteAsync($"DELETE FROM {t}").GetAwaiter().GetResult();
        db.ExecuteAsync("DELETE FROM crawl_state WHERE name LIKE 'insight.%'").GetAwaiter().GetResult();
        Store = new InsightStore(db);
        Loader = new InsightSeriesLoader(new HistoryStore(db), Store, Hidden, new StoredResourceStore(db));
        Engine = new InsightEngine(Loader, Settings, new FakeSiteSettings(), time ?? new FakeTimeProvider(NoonToday), new MemoryCache(new MemoryCacheOptions()));
    }

    /// <summary>A power series growing <paramref name="pctPerWeek"/> compounded, ending at <paramref name="end"/>.</summary>
    public static IEnumerable<(int Ago, long Power)> Weekly(double pctPerWeek, long end, int days)
    {
        var daily = Math.Pow(1 + pctPerWeek / 100, 1.0 / 7);
        return Enumerable.Range(0, days + 1).Select(i => (i, (long)Math.Round(end / Math.Pow(daily, i))));
    }

    public Task Player(long uid, int kid, IEnumerable<(int Ago, long Power)> series, long? aid = null, string? tag = null, long kills = 1_000_000, int tc = 20, string? name = null, int killsPerDay = 1000) =>
        PlayerRows(uid, series.Select(s => (s.Ago, kid, aid, tag, s.Power)), kills, tc, name, killsPerDay);

    public async Task PlayerRows(long uid, IEnumerable<(int Ago, int Kid, long? Aid, string? Tag, long Power)> rows, long kills = 1_000_000, int tc = 20, string? name = null, int killsPerDay = 1000)
    {
        foreach (var r in rows)
        {
            await Db.ExecuteAsync(
                "INSERT INTO player_snapshots (uid, day, governor_id, nick_name, kid, alliance_aid, alliance_tag, power, kills, tc_level, data_utc) "
                    + "VALUES (@uid, @day, @gid, @name, @kid, @aid, @tag, @power, @kills, @tc, @day)",
                new
                {
                    uid,
                    day = Today.AddDays(-r.Ago).ToDateTime(TimeOnly.MinValue),
                    gid = uid + 1_000_000,
                    name = name ?? "P" + uid,
                    kid = r.Kid,
                    aid = r.Aid,
                    tag = r.Tag,
                    power = r.Power,
                    kills = kills + (30 - r.Ago) * killsPerDay,
                    tc,
                }
            );
        }
    }

    public async Task Alliance(long aid, int kid, string tag, IEnumerable<(int Ago, long Power)> series, int members = 20)
    {
        foreach (var (ago, power) in series)
        {
            await Db.ExecuteAsync(
                "INSERT INTO alliance_snapshots (aid, day, kid, tag, name, power, member_count, data_utc) VALUES (@aid, @day, @kid, @tag, @tag, @power, @members, @day)",
                new { aid, day = Today.AddDays(-ago).ToDateTime(TimeOnly.MinValue), kid, tag, power, members }
            );
        }
    }

    public async Task Kingdom(int kid, IEnumerable<(int Ago, long Power)> series, long playerCount = 100, long? active = null)
    {
        foreach (var (ago, power) in series)
        {
            await Db.ExecuteAsync(
                "INSERT INTO kingdom_snapshots (kid, day, power, player_count, alliance_count, active_players, data_utc) VALUES (@kid, @day, @power, @playerCount, 10, @active, @day)",
                new { kid, day = Today.AddDays(-ago).ToDateTime(TimeOnly.MinValue), power, playerCount, active }
            );
        }
    }

    public Task Baseline(int kid, EntityKind kind, string metric, int window, int sample, long? playerCount, double? median, double[]? quantiles = null, int agoDays = 0) =>
        Store.UpsertBaselinesAsync([new BaselineRow(kid, kind, metric, Today.AddDays(-agoDays), window, sample, playerCount, median, null, null, quantiles, sample)], DateTime.UtcNow, CancellationToken.None);

    public static double[] LinearQuantiles(double step = 1_000_000) => Enumerable.Range(0, 101).Select(i => i * step).ToArray();
}
