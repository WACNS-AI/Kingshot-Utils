using System.Data.Common;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>
/// The stored kingdom list (spec S4 4.10): the latest stored snapshot of every kingdom, with 7-day growth and the KvK pairing,
/// held in memory for <c>kingdoms.list_cache_seconds</c>. Stored data only: no API call. Returns null while fewer than
/// <c>kingdoms.list_min_rows</c> kingdoms are stored, or when the store cannot be read, and the page then falls back to the live API page.
/// </summary>
public sealed class KingdomListStore(IMySqlDb db, IMemoryCache cache, TimeProvider time, ISettings? settings = null, ILogger<KingdomListStore>? log = null)
{
    public const string CacheKey = "kingdoms.stored-list";

    private const string LoadingKey = "kingdoms.stored-list.loading";

    // The store is scoped (one per request), so the read in flight lives in the shared cache and this lock only guards the claim.
    private static readonly object Claim = new();

    public async Task<IReadOnlyList<KingdomStoredRow>?> GetAsync(CancellationToken ct)
    {
        if (!cache.TryGetValue(CacheKey, out IReadOnlyList<KingdomStoredRow>? rows) || rows is null)
        {
            // Single flight: one visitor reads the list; the visitors who arrive meanwhile wait for that read (and share its failure),
            // so an expired entry or a store outage costs one set of heavy queries, not one per visitor.
            TaskCompletionSource<IReadOnlyList<KingdomStoredRow>?>? mine = null;
            TaskCompletionSource<IReadOnlyList<KingdomStoredRow>?>? theirs;
            lock (Claim)
            {
                if (cache.TryGetValue(CacheKey, out IReadOnlyList<KingdomStoredRow>? raced) && raced is not null)
                {
                    theirs = null;
                    rows = raced;
                }
                else if (!cache.TryGetValue(LoadingKey, out theirs) || theirs is null)
                {
                    mine = new TaskCompletionSource<IReadOnlyList<KingdomStoredRow>?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    cache.Set(LoadingKey, mine, TimeSpan.FromMinutes(1));
                }
            }

            if (mine is not null)
                rows = await LoadAsOwnerAsync(mine, ct);
            else if (theirs is not null)
            {
                try
                {
                    rows = await theirs.Task.WaitAsync(ct);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // The visitor who was reading went away: read it again.
                    return await GetAsync(ct);
                }
            }

            if (rows is null)
                return null;
        }

        return rows.Count < settings.ValueOf(KingdomSettings.ListMinRows) ? null : rows;
    }

    private async Task<IReadOnlyList<KingdomStoredRow>?> LoadAsOwnerAsync(TaskCompletionSource<IReadOnlyList<KingdomStoredRow>?> mine, CancellationToken ct)
    {
        try
        {
            var rows = await LoadAsync(ct);
            cache.Set(CacheKey, rows, TimeSpan.FromSeconds(settings.ValueOf(KingdomSettings.ListCacheSeconds)));
            mine.SetResult(rows);
            return rows;
        }
        catch (DbException ex)
        {
            // The store is down: the list falls back to the live API page, as it does before enough kingdoms are stored. Not cached.
            log?.LogWarning(ex, "The stored kingdom list could not be read");
            mine.SetResult(null);
            return null;
        }
        catch (Exception ex)
        {
            mine.SetException(ex);
            throw;
        }
        finally
        {
            // Only clear our own claim: if it expired and another visitor claimed a new read, that one stays.
            lock (Claim)
            {
                if (cache.TryGetValue(LoadingKey, out TaskCompletionSource<IReadOnlyList<KingdomStoredRow>?>? current) && ReferenceEquals(current, mine))
                    cache.Remove(LoadingKey);
            }
        }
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
        // The copy each kingdom had at least 7 days before its own newest day: the 7-day growth base. Per kingdom, so a kingdom
        // whose newest copy is older than the rest is not compared with itself (that would read as 0% growth). Always loaded:
        // under the api basis it is the fallback for kingdoms with no 7-day gain figure.
        var bases = await db.QueryAsync<BaseRow>(
            """
            SELECT s.kid AS Kid, s.power AS Power
            FROM kingdom_snapshots s
            JOIN (
                SELECT k.kid, MAX(k.day) AS day
                FROM kingdom_snapshots k
                JOIN (SELECT kid, MAX(day) AS latest FROM kingdom_snapshots GROUP BY kid) l ON l.kid = k.kid
                WHERE k.day <= l.latest - INTERVAL 7 DAY
                GROUP BY k.kid
            ) m ON m.kid = s.kid AND m.day = s.day
            """,
            readOnly: true,
            ct: ct
        );
        var baseline = bases.ToDictionary(b => b.Kid, b => b.Power);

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
