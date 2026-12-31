using System.Text;
using System.Threading.Channels;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Who is asking for MightPulse data on this async flow. Background work wraps its calls in <see cref="Use"/>; anything
/// not wrapped is a visitor's page load.
/// </summary>
public static class ApiCallSource
{
    public const string Visitor = "visitor";
    public const string RefreshButton = "refresh";
    public const string AutoRefresh = "auto";
    public const string HomeJob = "home";
    public const string Crawler = "crawler";
    public const string Admin = "admin";
    public const string SnapshotJob = "snapshot";
    public const string RosterSync = "roster";

    /// <summary>A player pressing Check on the rename-code verification (an interactive read, so it is not in <see cref="Background"/>).</summary>
    public const string Verify = "verify";

    /// <summary>A member pressing "Load it now" on the schedule page for a kingdom with no (or an old) stored game calendar (interactive; capped per day by <c>schedule.fetch_max_per_day</c>).</summary>
    public const string ScheduleFetch = "schedule-fetch";

    /// <summary>The transfers job.</summary>
    public const string Transfers = "transfers";

    /// <summary>A transfers page loading a kingdom no stored group covers (interactive; capped by the <c>transfers.page_load_*</c> settings).</summary>
    public const string TransfersPage = "transfers-page";

    /// <summary>
    /// Sources that count as background work (they share the background daily budget). Every job tag is listed here (at most 20
    /// characters, the width of <c>api_calls.source</c>); the crawler is the one job with a budget of its own.
    /// </summary>
    public static readonly string[] Background = [AutoRefresh, HomeJob, SnapshotJob, RosterSync, Transfers];

    private static readonly AsyncLocal<string?> Current = new();

    public static string Now => Current.Value ?? Visitor;

    /// <summary>Marks every call made until the returned scope is disposed as coming from <paramref name="source"/>.</summary>
    public static IDisposable Use(string source)
    {
        var previous = Current.Value;
        Current.Value = source;
        return new Scope(previous);
    }

    private sealed class Scope(string? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}

public sealed record ApiCall(
    DateTime Utc,
    string Source,
    string ResourceKey,
    string Status,
    string? Error,
    int? KeyId,
    int? RemainingDay,
    int? MaxAgeSeconds
)
{
    public string Kind => ResourceKey.Split(':', 2)[0];
}

/// <summary>Website reads since the start of the UTC day: answered (served, no API call) and not used (missed or failed).</summary>
public sealed record SiteCallsToday(int Answered, int NotUsed);

public sealed record ApiUsageRow(string Name, long Calls, long Charged);

public sealed record ApiUsageBucket(DateTime StartUtc, long Calls, long Charged);

public sealed record ApiUsageSummary(
    long Calls,
    long Charged,
    IReadOnlyList<ApiUsageRow> BySource,
    IReadOnlyList<ApiUsageRow> ByKind,
    IReadOnlyList<ApiUsageRow> ByStatus,
    IReadOnlyList<ApiUsageBucket> PerHour,
    IReadOnlyList<ApiUsageRow> TopResources
);

/// <summary>
/// The ledger of MightPulse data calls (<c>api_calls</c>): written through a bounded queue in batches, read by the
/// API usage page and by the background budget. "Charged" is estimated per key from the drop in the remaining daily
/// quota between consecutive calls (MightPulse does not charge /usage or the follow-up call after an update).
/// </summary>
public sealed class ApiCallLog(
    IMySqlDb db,
    ISiteSettingsService settings,
    TimeProvider time,
    SummaryCache cache,
    ILogger<ApiCallLog>? logger = null
)
    : BackgroundService
{
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PruneEvery = TimeSpan.FromHours(1);

    private readonly Channel<ApiCall> _queue = Channel.CreateBounded<ApiCall>(
        new BoundedChannelOptions(20_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true }
    );

    private readonly SemaphoreSlim _flushGate = new(1, 1);
    private DateTime _lastPrune = DateTime.MinValue;

    public void Record(ApiCall call) => _queue.Writer.TryWrite(call);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => WriteLoopAsync(stoppingToken));

    private async Task WriteLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(FlushEvery, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await FlushAsync(stoppingToken).ConfigureAwait(false);
                    await PruneIfDueAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger?.LogWarning(ex, "The API call log write failed; it will run again at the next tick");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        await FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    public async Task FlushAsync(CancellationToken ct = default)
    {
        await _flushGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var batch = new List<ApiCall>();
            while (_queue.Reader.TryRead(out var c))
            {
                batch.Add(c);
                if (batch.Count == 500)
                {
                    await InsertAsync(batch).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
                await InsertAsync(batch).ConfigureAwait(false);
        }
        finally
        {
            _flushGate.Release();
        }
    }

    private async Task InsertAsync(List<ApiCall> batch)
    {
        try
        {
            var sql = new StringBuilder(
                "INSERT INTO api_calls (utc, source, kind, resource_key, status, error, key_id, remaining_day, max_age_seconds) VALUES "
            );
            var args = new DynamicParameters();
            for (var i = 0; i < batch.Count; i++)
            {
                var c = batch[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append($"(@u{i},@s{i},@k{i},@r{i},@st{i},@e{i},@id{i},@rd{i},@ma{i})");
                args.Add($"u{i}", c.Utc);
                args.Add($"s{i}", c.Source);
                args.Add($"k{i}", c.Kind.Length > 20 ? c.Kind[..20] : c.Kind);
                args.Add($"r{i}", c.ResourceKey.Length > 760 ? c.ResourceKey[..760] : c.ResourceKey);
                args.Add($"st{i}", c.Status);
                args.Add($"e{i}", c.Error is { Length: > 40 } e ? e[..40] : c.Error);
                args.Add($"id{i}", c.KeyId);
                args.Add($"rd{i}", c.RemainingDay);
                args.Add($"ma{i}", c.MaxAgeSeconds);
            }

            await db.ExecuteAsync(sql.ToString(), args, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Saving {Count} API call records failed; they are dropped", batch.Count);
        }
    }

    private async Task PruneIfDueAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (now - _lastPrune < PruneEvery)
            return;
        _lastPrune = now;
        try
        {
            var days = (await settings.GetAsync(ct).ConfigureAwait(false)).ApiCallLogRetentionDays;
            if (days <= 0)
                return;
            while (
                await db.ExecuteAsync("DELETE FROM api_calls WHERE utc < @cutoff LIMIT 5000", new { cutoff = now.AddDays(-days) }, ct)
                    .ConfigureAwait(false) == 5000
            ) { }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Pruning the API call log failed");
        }
    }

    /// <summary>Website reads today: rows with no API key whose error starts with "site" (see <c>ResilientMightPulseClient</c>).</summary>
    public async Task<SiteCallsToday> SiteCallsTodayAsync(CancellationToken ct = default)
    {
        await FlushAsync(ct).ConfigureAwait(false);
        var today = time.GetUtcNow().UtcDateTime.Date;
        var row = await db.QuerySingleOrDefaultAsync<SiteCountsRow>(
                "SELECT COALESCE(SUM(error = 'site'), 0) AS Answered, COALESCE(SUM(error <> 'site'), 0) AS NotUsed "
                    + "FROM api_calls WHERE utc >= @today AND key_id IS NULL AND error LIKE 'site%'",
                new { today },
                ct: ct
            )
            .ConfigureAwait(false);
        return row is null ? new SiteCallsToday(0, 0) : new SiteCallsToday((int)row.Answered, (int)row.NotUsed);
    }

    /// <summary>One day's calls by source and kind (website reads left out), with the charged count and the units of daily quota spent.</summary>
    public sealed record ObservedRow(DateOnly Day, string Source, string Kind, long Calls, long Charged, long Spent);

    /// <summary>Website reads of one kind: answered (served, no API call) and not used (missed or failed).</summary>
    public sealed record SiteKindRow(string Kind, long Answered, long NotUsed);

    /// <summary>
    /// What the API calls of the UTC days from <paramref name="fromDay"/> up to (not including) <paramref name="toDay"/> cost, by day, source and kind.
    /// <c>Spent</c> is the drop in <c>remaining_day</c> from the previous call on the same account group (keys of one group share one
    /// allowance, so a group counts once, not once per key) the same day (0 when it did not drop):
    /// unlike <c>Charged</c> (0 or 1 a call) it shows that one batch call cost many units. Parallel calls on one key can move a few units
    /// between neighbouring rows, so the sum is approximate.
    /// </summary>
    public async Task<IReadOnlyList<ObservedRow>> ObservedAsync(DateOnly fromDay, DateOnly toDay, CancellationToken ct = default)
    {
        await FlushAsync(ct).ConfigureAwait(false);
        var rows = await db.QueryAsync<ObservedDbRow>(
                """
                WITH c AS (
                    SELECT a.utc, a.source, a.kind, a.error,
                           CASE WHEN a.remaining_day IS NOT NULL
                                     AND LAG(a.remaining_day) OVER w > a.remaining_day THEN 1
                                ELSE 0 END AS charged,
                           GREATEST(0, LAG(a.remaining_day) OVER w - a.remaining_day) AS spent
                    FROM api_calls a LEFT JOIN api_keys k ON k.id = a.key_id
                    WHERE a.utc >= @from AND a.utc < @to
                    WINDOW w AS (PARTITION BY COALESCE(k.account_group, CONCAT('key:', a.key_id)), DATE(a.utc) ORDER BY a.id)
                )
                SELECT DATE(utc) AS Day, source AS Source, kind AS Kind, COUNT(*) AS Calls,
                       COALESCE(SUM(charged), 0) AS Charged, COALESCE(SUM(spent), 0) AS Spent
                FROM c WHERE error IS NULL OR error NOT LIKE 'site%'
                GROUP BY DATE(utc), source, kind
                """,
                new { from = fromDay.ToDateTime(TimeOnly.MinValue), to = toDay.ToDateTime(TimeOnly.MinValue) },
                readOnly: true,
                ct: ct
            )
            .ConfigureAwait(false);
        return rows.Select(r => new ObservedRow(DateOnly.FromDateTime(r.Day), r.Source, r.Kind, r.Calls, (long)r.Charged, (long)r.Spent)).ToList();
    }

    /// <summary>Website reads by kind in the window (rows with no key whose error starts with "site"; see <see cref="SiteCallsTodayAsync"/>).</summary>
    public async Task<IReadOnlyList<SiteKindRow>> SiteKindsAsync(DateOnly fromDay, DateOnly toDay, CancellationToken ct = default)
    {
        await FlushAsync(ct).ConfigureAwait(false);
        var rows = await db.QueryAsync<SiteKindDbRow>(
                "SELECT kind AS Kind, COALESCE(SUM(error = 'site'), 0) AS Answered, COALESCE(SUM(error <> 'site'), 0) AS NotUsed "
                    + "FROM api_calls WHERE utc >= @from AND utc < @to AND key_id IS NULL AND error LIKE 'site%' GROUP BY kind",
                new { from = fromDay.ToDateTime(TimeOnly.MinValue), to = toDay.ToDateTime(TimeOnly.MinValue) },
                readOnly: true,
                ct: ct
            )
            .ConfigureAwait(false);
        return rows.Select(r => new SiteKindRow(r.Kind, (long)r.Answered, (long)r.NotUsed)).ToList();
    }

    private sealed class ObservedDbRow
    {
        public DateTime Day { get; set; }
        public string Source { get; set; } = "";
        public string Kind { get; set; } = "";
        public long Calls { get; set; }
        public decimal Charged { get; set; }
        public decimal Spent { get; set; }
    }

    private sealed class SiteKindDbRow
    {
        public string Kind { get; set; } = "";
        public decimal Answered { get; set; }
        public decimal NotUsed { get; set; }
    }

    private sealed class SiteCountsRow
    {
        public decimal Answered { get; set; }
        public decimal NotUsed { get; set; }
    }

    /// <summary>Calls made since the start of the current UTC day by any of <paramref name="sources"/> (queued ones included).</summary>
    public async Task<int> CallsTodayAsync(IReadOnlyList<string> sources, CancellationToken ct = default)
    {
        await FlushAsync(ct).ConfigureAwait(false);
        var today = time.GetUtcNow().UtcDateTime.Date;
        return await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM api_calls WHERE utc >= @today AND source IN @sources AND (error IS NULL OR error NOT LIKE 'site%')",
                new { today, sources },
                ct
            )
            .ConfigureAwait(false);
    }

    // Charged: this call's remaining daily quota is lower than the previous call's on the same key, the same UTC day.
    private const string WithCharged = """
        WITH c AS (
            SELECT id, utc, source, kind, resource_key, status,
                   CASE WHEN remaining_day IS NOT NULL
                             AND LAG(remaining_day) OVER (PARTITION BY key_id, DATE(utc) ORDER BY id) > remaining_day THEN 1
                        ELSE 0 END AS charged
            FROM api_calls WHERE utc >= @from AND utc < @to
        )
        """;

    /// <summary>
    /// The usage summary for a window, cached for <c>SummaryCacheSeconds</c>. The bounds are rounded down to the minute
    /// for the key, so repeat views (each asking for "now + 1 s") share one cached result.
    /// </summary>
    public async Task<ApiUsageSummary> SummaryAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        var ttl = TimeSpan.FromSeconds((await settings.GetAsync(ct).ConfigureAwait(false)).SummaryCacheSeconds);
        var key =
            "usage|"
            + RoundToMinute(fromUtc).ToString("o", System.Globalization.CultureInfo.InvariantCulture)
            + "|"
            + RoundToMinute(toUtc).ToString("o", System.Globalization.CultureInfo.InvariantCulture);
        return await cache.GetOrAddAsync(key, ttl, () => LoadSummaryAsync(fromUtc, toUtc, ct)).ConfigureAwait(false);
    }

    private static DateTime RoundToMinute(DateTime t) => new(t.Ticks - t.Ticks % TimeSpan.TicksPerMinute, t.Kind);

    private async Task<ApiUsageSummary> LoadSummaryAsync(DateTime fromUtc, DateTime toUtc, CancellationToken ct)
    {
        await FlushAsync(ct).ConfigureAwait(false);
        // The previous call of the day sits before the window; widen the scan by a day so LAG sees it, then filter.
        var args = new
        {
            from = fromUtc.AddDays(-1),
            to = toUtc,
            start = fromUtc,
        };
        async Task<IReadOnlyList<ApiUsageRow>> Group(string col, int limit = 50) =>
            (
                await db.QueryAsync<Row>(
                        $"{WithCharged} SELECT {col} AS Name, COUNT(*) AS Calls, SUM(charged) AS Charged FROM c WHERE utc >= @start "
                            + $"GROUP BY {col} ORDER BY Calls DESC LIMIT {limit}",
                        args,
                        readOnly: true,
                        ct: ct
                    )
                    .ConfigureAwait(false)
            )
                .Select(r => new ApiUsageRow(r.Name, r.Calls, (long)r.Charged))
                .ToList();

        var bySource = await Group("source").ConfigureAwait(false);
        var hours = await db.QueryAsync<HourRow>(
                $"{WithCharged} SELECT DATE_FORMAT(utc, '%Y-%m-%d %H:00:00') AS Hour, COUNT(*) AS Calls, SUM(charged) AS Charged FROM c WHERE utc >= @start GROUP BY Hour",
                args,
                readOnly: true,
                ct: ct
            )
            .ConfigureAwait(false);
        var byHour = hours.ToDictionary(h => h.Hour, StringComparer.Ordinal);
        var perHour = new List<ApiUsageBucket>();
        for (
            var t = new DateTime(fromUtc.Year, fromUtc.Month, fromUtc.Day, fromUtc.Hour, 0, 0, DateTimeKind.Utc);
            t < toUtc && perHour.Count < 2400;
            t = t.AddHours(1)
        )
        {
            var key = t.ToString("yyyy-MM-dd HH:00:00", System.Globalization.CultureInfo.InvariantCulture);
            perHour.Add(byHour.TryGetValue(key, out var h) ? new ApiUsageBucket(t, h.Calls, (long)h.Charged) : new ApiUsageBucket(t, 0, 0));
        }

        return new ApiUsageSummary(
            bySource.Sum(s => s.Calls),
            bySource.Sum(s => s.Charged),
            bySource,
            await Group("kind").ConfigureAwait(false),
            await Group("status").ConfigureAwait(false),
            perHour,
            await Group("resource_key", 15).ConfigureAwait(false)
        );
    }

    private sealed class Row
    {
        public string Name { get; set; } = "";
        public long Calls { get; set; }
        public decimal Charged { get; set; }
    }

    private sealed class HourRow
    {
        public string Hour { get; set; } = "";
        public long Calls { get; set; }
        public decimal Charged { get; set; }
    }
}
