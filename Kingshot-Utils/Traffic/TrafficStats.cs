using System.Globalization;
using System.Text;
using Kingshot_Utils.Data;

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
    string? Method = null,
    int Page = 1
)
{
    public const int PageSize = 50;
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

public sealed record TrafficSummary(
    TrafficTotals Totals,
    IReadOnlyList<TrafficBucket> Series,
    bool Hourly,
    IReadOnlyList<TrafficTop> Paths,
    IReadOnlyList<TrafficTop> Countries,
    IReadOnlyList<TrafficTop> Devices,
    IReadOnlyList<TrafficTop> Browsers,
    IReadOnlyList<TrafficTop> Systems,
    IReadOnlyList<TrafficTop> Statuses,
    IReadOnlyList<TrafficTop> Ips,
    IReadOnlyList<TrafficTop> Referers
);

public sealed record TrafficRows(IReadOnlyList<TrafficRow> Rows, long Total, int Page)
{
    public int Pages => (int)Math.Max(1, (Total + TrafficQuery.PageSize - 1) / TrafficQuery.PageSize);
}

/// <summary>Read side of <c>request_log</c> for the Traffic admin page.</summary>
public sealed class TrafficStats(IMySqlDb db)
{
    public const int TopCount = 10;

    /// <summary>Hourly buckets up to this span, daily beyond.</summary>
    public static readonly TimeSpan HourlyUpTo = TimeSpan.FromDays(3);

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
                skip = (Math.Max(1, q.Page) - 1) * TrafficQuery.PageSize,
                take = TrafficQuery.PageSize,
            }
        );
    }

    public async Task<TrafficSummary> SummaryAsync(TrafficQuery q, CancellationToken ct = default)
    {
        var (where, args) = Filter(q);
        var totals =
            await db.QuerySingleOrDefaultAsync<TotalsRow>(
                "SELECT COUNT(*) AS Requests, COUNT(DISTINCT ip) AS UniqueIps, COUNT(DISTINCT user_id) AS Users, "
                    + "COALESCE(SUM(status BETWEEN 400 AND 499), 0) AS ClientErrors, COALESCE(SUM(status >= 500), 0) AS ServerErrors, "
                    + $"COALESCE(AVG(duration_ms), 0) AS AvgMs FROM request_log {where}",
                args,
                readOnly: true,
                ct: ct
            ) ?? new TotalsRow();

        var hourly = q.ToUtc - q.FromUtc <= HourlyUpTo;
        var bucketSql = hourly ? "DATE_FORMAT(utc, '%Y-%m-%d %H:00:00')" : "DATE_FORMAT(utc, '%Y-%m-%d 00:00:00')";
        var counted = await db.QueryAsync<BucketRow>(
            $"SELECT {bucketSql} AS Bucket, COUNT(*) AS Count FROM request_log {where} GROUP BY Bucket",
            args,
            readOnly: true,
            ct: ct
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

        Task<IReadOnlyList<TrafficTop>> Top(string expr) => TopAsync(expr, where, args, ct);

        return new TrafficSummary(
            new TrafficTotals(
                totals.Requests,
                totals.UniqueIps,
                totals.Users,
                (long)totals.ClientErrors,
                (long)totals.ServerErrors,
                (double)totals.AvgMs
            ),
            series,
            hourly,
            await Top("path"),
            await Top("COALESCE(country, '-')"),
            await Top("device"),
            await Top("COALESCE(browser, '-')"),
            await Top("COALESCE(os, '-')"),
            await Top("CONCAT(FLOOR(status / 100), 'xx')"),
            await Top("COALESCE(ip, '-')"),
            await Top("referer")
        );
    }

    private async Task<IReadOnlyList<TrafficTop>> TopAsync(string expr, string where, object args, CancellationToken ct)
    {
        var rows = await db.QueryAsync<TopRow>(
            $"SELECT {expr} AS Name, COUNT(*) AS Count FROM request_log {where} AND {expr} IS NOT NULL GROUP BY Name ORDER BY Count DESC, Name LIMIT {TopCount}",
            args,
            readOnly: true,
            ct: ct
        );
        return rows.Select(r => new TrafficTop(r.Name, r.Count)).ToList();
    }

    /// <summary>Every request row logged under <paramref name="traceId"/>, oldest first.</summary>
    public async Task<IReadOnlyList<TrafficRow>> ForTraceAsync(string traceId, CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                "SELECT id AS Id, utc AS Utc, method AS Method, path AS Path, query AS Query, status AS Status, duration_ms AS DurationMs, ip AS Ip, "
                    + "country AS Country, region AS Region, city AS City, user_agent AS UserAgent, device AS Device, os AS Os, browser AS Browser, "
                    + "is_bot AS IsBot, is_static AS IsStatic, user_id AS UserId, is_owner AS IsOwner, referer AS Referer, trace_id AS TraceId "
                    + "FROM request_log WHERE trace_id = @traceId ORDER BY id",
                new { traceId },
                readOnly: true,
                ct: ct
            )
        )
            .Select(r => r.ToRow())
            .ToList();

    public async Task<TrafficRows> RowsAsync(TrafficQuery q, CancellationToken ct = default)
    {
        var (where, args) = Filter(q);
        var total = await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM request_log {where}", args, ct);
        var rows = await db.QueryAsync<Row>(
            "SELECT id AS Id, utc AS Utc, method AS Method, path AS Path, query AS Query, status AS Status, duration_ms AS DurationMs, ip AS Ip, "
                + "country AS Country, region AS Region, city AS City, user_agent AS UserAgent, device AS Device, os AS Os, browser AS Browser, "
                + $"is_bot AS IsBot, is_static AS IsStatic, user_id AS UserId, is_owner AS IsOwner, referer AS Referer, trace_id AS TraceId FROM request_log {where} "
                + "ORDER BY id DESC LIMIT @skip, @take",
            args,
            readOnly: true,
            ct: ct
        );
        return new TrafficRows(rows.Select(r => r.ToRow()).ToList(), total, Math.Max(1, q.Page));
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
