using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>
/// The stored kingdom list (spec S4 4.10): the latest stored snapshot of every kingdom, with 7-day growth and the KvK pairing,
/// held in memory for <c>kingdoms.list_cache_seconds</c>. Stored data only: no API call. Returns null while fewer than
/// <c>kingdoms.list_min_rows</c> kingdoms are stored, and the page then falls back to the live API page.
/// </summary>
public sealed class KingdomListStore(IMySqlDb db, IMemoryCache cache, TimeProvider time, ISettings? settings = null)
{
    public const string CacheKey = "kingdoms.stored-list";

    public async Task<IReadOnlyList<KingdomStoredRow>?> GetAsync(CancellationToken ct)
    {
        if (!cache.TryGetValue(CacheKey, out IReadOnlyList<KingdomStoredRow>? rows) || rows is null)
        {
            rows = await LoadAsync(ct);
            cache.Set(CacheKey, rows, TimeSpan.FromSeconds(settings.ValueOf(KingdomSettings.ListCacheSeconds)));
        }

        return rows.Count < settings.ValueOf(KingdomSettings.ListMinRows) ? null : rows;
    }

    private async Task<IReadOnlyList<KingdomStoredRow>> LoadAsync(CancellationToken ct)
    {
        var latest = await db.QueryAsync<LatestRow>(
            """
            SELECT s.kid AS Kid, s.name AS Name, s.day AS Day, s.power AS Power, s.player_count AS Players,
                   s.alliance_count AS Alliances, s.age_days AS AgeDays, s.active_30d AS Active30d,
                   s.power_gain_7d AS PowerGain7d, s.power_rank AS PowerRank
            FROM kingdom_snapshots s
            JOIN (SELECT kid, MAX(day) AS day FROM kingdom_snapshots GROUP BY kid) m ON m.kid = s.kid AND m.day = s.day
            """,
            readOnly: true,
            ct: ct
        );
        if (latest.Count == 0)
            return [];

        var basis = settings.ValueOf(KingdomSettings.GrowthBasis);
        var baseline = new Dictionary<int, long?>();
        if (string.Equals(basis, "snapshots", StringComparison.Ordinal))
        {
            // The copy each kingdom had about a week before its newest day: the 7-day growth base.
            var before = latest.Max(r => r.Day).AddDays(-7);
            var bases = await db.QueryAsync<BaseRow>(
                """
                SELECT s.kid AS Kid, s.power AS Power
                FROM kingdom_snapshots s
                JOIN (SELECT kid, MAX(day) AS day FROM kingdom_snapshots WHERE day <= @before GROUP BY kid) m ON m.kid = s.kid AND m.day = s.day
                """,
                new { before },
                readOnly: true,
                ct: ct
            );
            baseline = bases.ToDictionary(b => b.Kid, b => b.Power);
        }

        var pairs = await PairsAsync(ct);
        return latest
            .Select(r => new KingdomStoredRow(
                r.Kid,
                r.Name,
                r.Day,
                r.Power,
                r.Players,
                r.Alliances,
                r.AgeDays,
                r.Active30d,
                r.PowerGain7d,
                r.PowerRank,
                GrowthOf(r, baseline.GetValueOrDefault(r.Kid), basis),
                pairs.TryGetValue(r.Kid, out var paired) ? paired : null
            ))
            .OrderBy(r => r.Kid)
            .ToList();
    }

    /// <summary>Growth in percent from the chosen basis; the other basis is the fallback when the chosen one has no figure.</summary>
    public static double? GrowthOf(LatestRow r, long? baseline, string basis)
    {
        double? fromSnapshots = r.Power is { } now && baseline is > 0 ? (now - baseline.Value) * 100d / baseline.Value : null;
        double? fromApi = r.Power is { } p && r.PowerGain7d is { } gain && p - gain > 0 ? gain * 100d / (p - gain) : null;
        return string.Equals(basis, "api", StringComparison.Ordinal) ? fromApi ?? fromSnapshots : fromSnapshots ?? fromApi;
    }

    /// <summary>The KvK pairing of each kingdom, both ways (the first pairing read wins when a kingdom has two).</summary>
    private async Task<IReadOnlyDictionary<int, int>> PairsAsync(CancellationToken ct)
    {
        var rows = await db.QueryAsync<PairRow>(
            "SELECT kid AS Kid, opponent_kid AS Opponent FROM kvk_matchups WHERE opponent_kid IS NOT NULL",
            readOnly: true,
            ct: ct
        );
        var pairs = new Dictionary<int, int>();
        foreach (var r in rows)
        {
            pairs.TryAdd(r.Kid, r.Opponent);
            pairs.TryAdd(r.Opponent, r.Kid);
        }

        return pairs;
    }

    public sealed class LatestRow
    {
        public int Kid { get; set; }
        public string? Name { get; set; }
        public DateTime Day { get; set; }
        public long? Power { get; set; }
        public long? Players { get; set; }
        public long? Alliances { get; set; }
        public long? AgeDays { get; set; }
        public long? Active30d { get; set; }
        public long? PowerGain7d { get; set; }
        public int? PowerRank { get; set; }
    }

    private sealed class BaseRow
    {
        public int Kid { get; set; }
        public long? Power { get; set; }
    }

    private sealed class PairRow
    {
        public int Kid { get; set; }
        public int Opponent { get; set; }
    }
}
