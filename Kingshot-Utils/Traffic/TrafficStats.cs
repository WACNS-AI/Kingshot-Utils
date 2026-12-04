using System.Globalization;
using System.Text;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using MySqlConnector;

namespace Kingshot_Utils.Traffic;

/// <summary>Filters shared by the summary, the charts and the table. <see cref="ToUtc"/> is exclusive.</summary>
public sealed record TrafficQuery(
    DateTime FromUtc,
    DateTime ToUtc,
    string? Ip = null,
    string? Path = null,
    string? Status = null,
    string? Country = null,
    long? UserId = null,
    bool? Bot = null,
    bool IncludeStatic = false,
    string? Method = null
)
{
    /// <summary>Only the fallback; the admin page passes its configured page size.</summary>
    public const int DefaultSize = 50;

    /// <summary>Rows per page of the request-log table.</summary>
    public int Size { get; init; } = DefaultSize;

    /// <summary>The <c>before</c> and <c>after</c> cursors of the table (see <see cref="KeysetCursor"/>); garbage means the first page.</summary>
    public string? Before { get; init; }

    public string? After { get; init; }
}

public enum TrafficTopKind
{
    Paths,
    Countries,
    Devices,
    Browsers,
    Systems,
    Statuses,
    Ips,
    Referers,
}

public sealed record TrafficTotals(long Requests, long UniqueIps, long Users, long ClientErrors, long ServerErrors, double AvgMs);

public sealed record TrafficBucket(DateTime StartUtc, long Count);

public sealed record TrafficTop(string Name, long Count);

public sealed record TrafficRow(
    long Id,
    DateTime Utc,
    string Method,
    string Path,
    string? Query,
    int Status,
    int DurationMs,
    string? Ip,
    string? Country,
    string? Region,
    string? City,
    string? UserAgent,
    string Device,
    string? Os,
    string? Browser,
    bool IsBot,
    bool IsStatic,
    long? UserId,
    bool IsOwner,
    string? Referer,
    string? TraceId = null
);

/// <summary>
/// The summary. A top list that was not requested is absent from <see cref="Tops"/> (not empty), so the view can
/// tell "not loaded" from "no data".
/// </summary>
public sealed record TrafficSummary(
    TrafficTotals Totals,
    IReadOnlyList<TrafficBucket> Series,
    bool Hourly,
    IReadOnlyDictionary<TrafficTopKind, IReadOnlyList<TrafficTop>> Tops,
    DateTime AsOfUtc
);

/// <summary>One route template's durations in the window: nearest-rank p50 and p95, and the slowest request.</summary>
public sealed record RouteLatency(string Route, long Samples, int P50Ms, int P95Ms, int MaxMs);

/// <summary>A traffic read ran past <c>SummaryTimeoutSeconds</c> and was cancelled.</summary>
public sealed class TrafficTooSlowException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Read side of <c>request_log</c> for the Traffic admin page.</summary>
public sealed class TrafficStats(IMySqlDb db, ISiteSettingsService settings, SummaryCache cache, TimeProvider time)
{
    public const int TopCount = 10;

    /// <summary>Hourly buckets up to this span, daily beyond.</summary>
    public static readonly TimeSpan HourlyUpTo = TimeSpan.FromDays(3);

    private const string RowColumns =
        "id AS Id, utc AS Utc, method AS Method, path AS Path, query AS Query, status AS Status, duration_ms AS DurationMs, ip AS Ip, "
        + "country AS Country, region AS Region, city AS City, user_agent AS UserAgent, device AS Device, os AS Os, browser AS Browser, "
        + "is_bot AS IsBot, is_static AS IsStatic, user_id AS UserId, is_owner AS IsOwner, referer AS Referer, trace_id AS TraceId";

    /// <summary>Test seam: rewrites a query before its timeout hint is added.</summary>
    internal Func<string, string>? SqlTransform { get; set; }

    private static (string Where, object Args) Filter(TrafficQuery q)
    {
        var w = new StringBuilder("WHERE utc >= @from AND utc < @to");
        if (!string.IsNullOrWhiteSpace(q.Ip))
            w.Append(" AND ip = @ip");
        if (!string.IsNullOrWhiteSpace(q.Path))
            w.Append($" AND path LIKE CONCAT('%', @path, '%') {SqlLike.EscapeClause}");
        int? statusExact = null,
            statusFrom = null,
            statusTo = null;
        if (q.Status is { Length: 3 } st)
        {
            if (st[1..] == "xx" && st[0] is >= '1' and <= '5')
            {
                statusFrom = (st[0] - '0') * 100;
                statusTo = statusFrom + 99;
                w.Append(" AND status BETWEEN @statusFrom AND @statusTo");
            }
            else if (int.TryParse(st, NumberStyles.None, CultureInfo.InvariantCulture, out var code))
            {
                statusExact = code;
                w.Append(" AND status = @statusExact");
            }
        }

        if (!string.IsNullOrWhiteSpace(q.Country))
            w.Append(q.Country == "-" ? " AND country IS NULL" : " AND country = @country");
        if (q.UserId is not null)
            w.Append(" AND user_id = @userId");
        if (q.Bot is { } bot)
            w.Append(bot ? " AND is_bot = 1" : " AND is_bot = 0");
        if (!q.IncludeStatic)
            w.Append(" AND is_static = 0");
        if (!string.IsNullOrWhiteSpace(q.Method))
            w.Append(" AND method = @method");

        return (
            w.ToString(),
            new
            {
                from = q.FromUtc,
                to = q.ToUtc,
                ip = q.Ip?.Trim(),
                path = q.Path is null ? null : SqlLike.Escape(q.Path.Trim()),
                statusExact,
                statusFrom,
                statusTo,
                country = q.Country?.Trim().ToUpperInvariant(),
                userId = q.UserId,
                method = q.Method?.Trim().ToUpperInvariant(),
            }
        );
    }

    // ------------------------------------------------------------------ SQL (the one source for runs and tests)

    private static string TotalsSql(string where) =>
        "SELECT COUNT(*) AS Requests, COUNT(DISTINCT ip) AS UniqueIps, COUNT(DISTINCT user_id) AS Users, "
        + "COALESCE(SUM(status BETWEEN 400 AND 499), 0) AS ClientErrors, COALESCE(SUM(status >= 500), 0) AS ServerErrors, "
        + $"COALESCE(AVG(duration_ms), 0) AS AvgMs FROM request_log {where}";

    private static string SeriesSql(string where, bool hourly)
    {
        var bucket = hourly ? "DATE_FORMAT(utc, '%Y-%m-%d %H:00:00')" : "DATE_FORMAT(utc, '%Y-%m-%d 00:00:00')";
        return $"SELECT {bucket} AS Bucket, COUNT(*) AS Count FROM request_log {where} GROUP BY Bucket";
    }

    private static string TopExpr(TrafficTopKind kind) =>
        kind switch
        {
            TrafficTopKind.Paths => "path",
            TrafficTopKind.Countries => "COALESCE(country, '-')",
            TrafficTopKind.Devices => "device",
            TrafficTopKind.Browsers => "COALESCE(browser, '-')",
            TrafficTopKind.Systems => "COALESCE(os, '-')",
            TrafficTopKind.Statuses => "CONCAT(FLOOR(status / 100), 'xx')",
            TrafficTopKind.Ips => "COALESCE(ip, '-')",
            TrafficTopKind.Referers => "referer",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private static string TopSql(TrafficTopKind kind, string where)
    {
        var expr = TopExpr(kind);
        return $"SELECT {expr} AS Name, COUNT(*) AS Count FROM request_log {where} AND {expr} IS NOT NULL GROUP BY Name ORDER BY Count DESC, Name LIMIT {TopCount}";
    }

    /// <summary>
    /// One row per route template with enough samples. The inner query ranks each route's durations (ROW_NUMBER) and counts
    /// them (COUNT OVER); the outer query takes the row at CEIL(p × n), the nearest-rank percentile. Requests without a
    /// route (old rows, unmatched paths) are left out.
    /// </summary>
    private static string RouteLatencySql(string where) =>
        "SELECT route AS Route, COUNT(*) AS Samples, "
        + "MAX(CASE WHEN rn = CEIL(0.50 * n) THEN duration_ms END) AS P50Ms, "
        + "MAX(CASE WHEN rn = CEIL(0.95 * n) THEN duration_ms END) AS P95Ms, "
        + "MAX(duration_ms) AS MaxMs "
        + "FROM (SELECT route, duration_ms, "
        + "ROW_NUMBER() OVER (PARTITION BY route ORDER BY duration_ms) AS rn, "
        + "COUNT(*) OVER (PARTITION BY route) AS n "
        + $"FROM request_log {where} AND route IS NOT NULL) AS ranked "
        + "GROUP BY route HAVING COUNT(*) >= @minSamples ORDER BY P95Ms DESC, route LIMIT @rows";

    private static string CountSql(string where) => $"SELECT COUNT(*) FROM request_log {where}";

    private static string IdsSql(string where, string order) =>
        $"SELECT id AS Id, utc AS Utc FROM request_log {where} ORDER BY {order} LIMIT @take";

    private static string RowsSql(string where) =>
        $"SELECT {RowColumns} FROM request_log {where} AND id IN @ids ORDER BY utc DESC, id DESC";

    /// <summary>Every statement a summary with all kinds open plus a rows page runs, before any timeout hint.</summary>
    internal static IReadOnlyList<string> BuildSql(TrafficQuery q)
    {
        var (where, _) = Filter(q);
        var hourly = q.ToUtc - q.FromUtc <= HourlyUpTo;
        var sql = new List<string> { TotalsSql(where), SeriesSql(where, hourly) };
        sql.AddRange(Enum.GetValues<TrafficTopKind>().Select(kind => TopSql(kind, where)));
        sql.Add(RouteLatencySql(where));
        sql.Add(CountSql(where));
        sql.Add(IdsSql(where, "utc DESC, id DESC"));
        sql.Add(RowsSql(where));
        return sql;
    }

    /// <summary>Inserts <c>/*+ MAX_EXECUTION_TIME(ms) */</c> right after the first SELECT.</summary>
    public static string WithTimeout(string selectSql, int seconds)
    {
        var at = selectSql.IndexOf("SELECT", StringComparison.Ordinal);
        if (at < 0)
            return selectSql;
        var end = at + "SELECT".Length;
        return selectSql[..end] + $" /*+ MAX_EXECUTION_TIME({seconds * 1000}) */" + selectSql[end..];
    }

    private string Hinted(string sql, int seconds) => WithTimeout(SqlTransform?.Invoke(sql) ?? sql, seconds);

    /// <summary>
    /// The per-query time limit: every <see cref="RunAsync{T}"/> gets its own <c>SummaryTimeoutSeconds</c>, measured
    /// from when that query starts, on top of the caller's own cancellation (which is never remapped). The server hint
    /// usually ends a slow SELECT with error 3024; the limit also catches a query that the server ends without an error.
    /// </summary>
    private sealed class QueryLimit(CancellationToken caller, int seconds)
    {
        public int Seconds { get; } = seconds;

        public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> query)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(caller);
            cts.CancelAfter(TimeSpan.FromSeconds(seconds));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var result = await query(cts.Token);
                // The server hint can end a slow query quietly (no error, partial result). A query that ran to the
                // full limit was cut short, so it is reported rather than returned as if complete.
                if (watch.Elapsed >= TimeSpan.FromSeconds(seconds))
                    throw new TrafficTooSlowException("The traffic query ran past its time limit.");
                return result;
            }
            catch (MySqlException ex) when (ex.Number == 3024 || ex.ErrorCode == MySqlErrorCode.CommandTimeoutExpired)
            {
                throw new TrafficTooSlowException("The traffic query ran past its time limit.", ex);
            }
            catch (OperationCanceledException ex) when (cts.IsCancellationRequested && !caller.IsCancellationRequested)
            {
                throw new TrafficTooSlowException("The traffic query ran past its time limit.", ex);
            }
        }
    }

    // ------------------------------------------------------------------ summary

    /// <summary>
    /// Runs the totals, the series and one query per kind in <paramref name="open"/>, each cached for
    /// <c>SummaryCacheSeconds</c> under a key that holds the part and every filter.
    /// </summary>
    public async Task<TrafficSummary> SummaryAsync(TrafficQuery q, IReadOnlySet<TrafficTopKind> open, CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        var ttl = TimeSpan.FromSeconds(s.SummaryCacheSeconds);
        var (where, args) = Filter(q);
        var hourly = q.ToUtc - q.FromUtc <= HourlyUpTo;
        // Cached queries can outlive a disconnected caller and are still bounded by the per-query time limit.
        var deadline = new QueryLimit(ttl > TimeSpan.Zero ? CancellationToken.None : ct, s.SummaryTimeoutSeconds);

        var totals = await cache.GetOrAddAsync(CacheKey(q, "totals"), ttl, () => LoadTotals(deadline, where, args), ct);
        var series = await cache.GetOrAddAsync(CacheKey(q, "series"), ttl, () => LoadSeries(deadline, q, where, args, hourly), ct);
        var tops = new Dictionary<TrafficTopKind, IReadOnlyList<TrafficTop>>();
        foreach (var kind in Enum.GetValues<TrafficTopKind>())
            if (open.Contains(kind))
                tops[kind] = await cache.GetOrAddAsync(CacheKey(q, kind.ToString()), ttl, () => LoadTop(deadline, kind, where, args), ct);

        return new TrafficSummary(totals, series, hourly, tops, time.GetUtcNow().UtcDateTime);
    }

    private static string CacheKey(TrafficQuery q, string part)
    {
        static string Field(string? v) => v is null ? "" : "=" + Uri.EscapeDataString(v);
        return "traffic|"
            + string.Join(
                '|',
                part,
                q.FromUtc.ToString("o", CultureInfo.InvariantCulture),
                q.ToUtc.ToString("o", CultureInfo.InvariantCulture),
                Field(q.Ip?.Trim()),
                Field(q.Path?.Trim()),
                Field(q.Status),
                Field(q.Country?.Trim().ToUpperInvariant()),
                Field(q.UserId?.ToString(CultureInfo.InvariantCulture)),
                Field(
                    q.Bot is null ? null
                    : q.Bot.Value ? "bot"
                    : "human"
                ),
                Field(q.IncludeStatic ? "static" : null),
                Field(q.Method?.Trim().ToUpperInvariant())
            );
    }

    private async Task<TrafficTotals> LoadTotals(QueryLimit d, string where, object args)
    {
        var row =
            await d.RunAsync(ct =>
                db.QuerySingleOrDefaultAsync<TotalsRow>(Hinted(TotalsSql(where), d.Seconds), args, readOnly: true, ct: ct)
            ) ?? new TotalsRow();
        return new TrafficTotals(row.Requests, row.UniqueIps, row.Users, (long)row.ClientErrors, (long)row.ServerErrors, (double)row.AvgMs);
    }

    private async Task<IReadOnlyList<TrafficBucket>> LoadSeries(QueryLimit d, TrafficQuery q, string where, object args, bool hourly)
    {
        var counted = await d.RunAsync(ct =>
            db.QueryAsync<BucketRow>(Hinted(SeriesSql(where, hourly), d.Seconds), args, readOnly: true, ct: ct)
        );
        var byBucket = counted.ToDictionary(b => b.Bucket, b => b.Count, StringComparer.Ordinal);
        var series = new List<TrafficBucket>();
        var step = hourly ? TimeSpan.FromHours(1) : TimeSpan.FromDays(1);
        var start = hourly
            ? new DateTime(q.FromUtc.Year, q.FromUtc.Month, q.FromUtc.Day, q.FromUtc.Hour, 0, 0, DateTimeKind.Utc)
            : new DateTime(q.FromUtc.Year, q.FromUtc.Month, q.FromUtc.Day, 0, 0, 0, DateTimeKind.Utc);
        for (var t = start; t < q.ToUtc && series.Count < 2000; t += step)
        {
            var key = t.ToString("yyyy-MM-dd HH:00:00", CultureInfo.InvariantCulture);
            series.Add(new TrafficBucket(t, byBucket.TryGetValue(key, out var c) ? c : 0));
        }

        return series;
    }

    private async Task<IReadOnlyList<TrafficTop>> LoadTop(QueryLimit d, TrafficTopKind kind, string where, object args)
    {
        var rows = await d.RunAsync(ct => db.QueryAsync<TopRow>(Hinted(TopSql(kind, where), d.Seconds), args, readOnly: true, ct: ct));
        return rows.Select(r => new TrafficTop(r.Name, r.Count)).ToList();
    }

    /// <summary>
    /// The "Slowest routes" report for the same filter and window as the summary. Cached like the summary parts; the two
    /// settings that shape the list are part of the key, so a saved change is not hidden by an earlier cached list.
    /// </summary>
    public async Task<IReadOnlyList<RouteLatency>> RouteLatencyAsync(TrafficQuery q, CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        var ttl = TimeSpan.FromSeconds(s.SummaryCacheSeconds);
        var deadline = new QueryLimit(ttl > TimeSpan.Zero ? CancellationToken.None : ct, s.SummaryTimeoutSeconds);
        var (where, args) = Filter(q);
        var part = $"routes:{s.RouteLatencyMinSamples}:{s.RouteLatencyRows}";
        return await cache.GetOrAddAsync(
            CacheKey(q, part),
            ttl,
            () => LoadRoutes(deadline, where, args, s.RouteLatencyMinSamples, s.RouteLatencyRows),
            ct
        );
    }

    private async Task<IReadOnlyList<RouteLatency>> LoadRoutes(QueryLimit d, string where, object args, int minSamples, int rows)
    {
        var p = new DynamicParameters(args);
        p.Add("minSamples", minSamples);
        p.Add("rows", rows);
        var found = await d.RunAsync(ct => db.QueryAsync<RouteRow>(Hinted(RouteLatencySql(where), d.Seconds), p, readOnly: true, ct: ct));
        return found.Select(r => new RouteLatency(r.Route, r.Samples, r.P50Ms, r.P95Ms, r.MaxMs)).ToList();
    }

    /// <summary>Every request row logged under <paramref name="traceId"/>, oldest first.</summary>
    public async Task<IReadOnlyList<TrafficRow>> ForTraceAsync(string traceId, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {RowColumns} FROM request_log WHERE trace_id = @traceId ORDER BY id",
                new { traceId },
                readOnly: true,
                ct: ct
            )
        )
            .Select(r => r.ToRow())
            .ToList();

    // ------------------------------------------------------------------ rows

    /// <summary>
    /// One page of the request log, newest first, read from the cursor in <see cref="TrafficQuery.Before"/> or
    /// <see cref="TrafficQuery.After"/>. Selects only the (utc, id) of the page and then fetches those rows, so the wide
    /// columns are never sorted. The total counts every row the filters match.
    /// </summary>
    public async Task<KeysetPage<TrafficRow>> RowsAsync(TrafficQuery q, CancellationToken ct = default)
    {
        var (where, args) = Filter(q);
        var d = new QueryLimit(ct, (await settings.GetAsync(ct)).SummaryTimeoutSeconds);

        var total = await d.RunAsync(t => db.ExecuteScalarAsync<long>(Hinted(CountSql(where), d.Seconds), args, t));
        var request = KeysetRequest.From(q.Before, q.After, q.Size);
        if (total == 0)
            return KeysetPage<TrafficRow>.Empty(request.Size);

        var pageArgs = new DynamicParameters(args);
        var (seek, order) = request.Seek("utc", "id", pageArgs);
        pageArgs.Add("take", request.Take);
        var pageWhere = seek is null ? where : $"{where} AND {seek}";
        var ids = await d.RunAsync(t => db.QueryAsync<IdRow>(Hinted(IdsSql(pageWhere, order), d.Seconds), pageArgs, readOnly: true, ct: t));
        var page = request.Finish(ids, i => KeysetCursor.Format(i.Utc, i.Id)).WithTotal(total);
        if (page.IsEmpty)
            return page.With<TrafficRow>([]);

        var rowArgs = new DynamicParameters(args);
        rowArgs.Add("ids", page.Items.Select(i => i.Id).ToList());
        var rows = await d.RunAsync(t => db.QueryAsync<Row>(Hinted(RowsSql(where), d.Seconds), rowArgs, readOnly: true, ct: t));
        return page.With(rows.Select(r => r.ToRow()).ToList());
    }

    private sealed class TotalsRow
    {
        public long Requests { get; set; }
        public long UniqueIps { get; set; }
        public long Users { get; set; }
        public decimal ClientErrors { get; set; }
        public decimal ServerErrors { get; set; }
        public decimal AvgMs { get; set; }
    }

    private sealed class BucketRow
    {
        public string Bucket { get; set; } = "";
        public long Count { get; set; }
    }

    private sealed class TopRow
    {
        public string Name { get; set; } = "";
        public long Count { get; set; }
    }

    private sealed class RouteRow
    {
        public string Route { get; set; } = "";
        public long Samples { get; set; }
        public int P50Ms { get; set; }
        public int P95Ms { get; set; }
        public int MaxMs { get; set; }
    }

    private sealed class IdRow
    {
        public long Id { get; set; }
        public DateTime Utc { get; set; }
    }

    private sealed class Row
    {
        public long Id { get; set; }
        public DateTime Utc { get; set; }
        public string Method { get; set; } = "";
        public string Path { get; set; } = "";
        public string? Query { get; set; }
        public int Status { get; set; }
        public int DurationMs { get; set; }
        public string? Ip { get; set; }
        public string? Country { get; set; }
        public string? Region { get; set; }
        public string? City { get; set; }
        public string? UserAgent { get; set; }
        public string Device { get; set; } = "";
        public string? Os { get; set; }
        public string? Browser { get; set; }
        public bool IsBot { get; set; }
        public bool IsStatic { get; set; }
        public long? UserId { get; set; }
        public bool IsOwner { get; set; }
        public string? Referer { get; set; }
        public string? TraceId { get; set; }

        public TrafficRow ToRow() =>
            new(
                Id,
                DateTime.SpecifyKind(Utc, DateTimeKind.Utc),
                Method,
                Path,
                Query,
                Status,
                DurationMs,
                Ip,
                Country,
                Region,
                City,
                UserAgent,
                Device,
                Os,
                Browser,
                IsBot,
                IsStatic,
                UserId,
                IsOwner,
                Referer,
                TraceId
            );
    }
}
