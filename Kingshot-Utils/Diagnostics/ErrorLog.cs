using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Data;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Traffic;

namespace Kingshot_Utils.Diagnostics;

public sealed record ErrorEntry(
    long Id,
    DateTime Utc,
    string TraceId,
    string Source,
    string? Method,
    string? Path,
    string? Query,
    long? UserId,
    string? Ip,
    string ExceptionType,
    string Message,
    string Detail
);

/// <summary>
/// Unhandled errors, one row each, keyed by the trace id the visitor sees as the reference. Recording never fails the
/// request it describes: a database error is written to the console logger and swallowed. Text is redacted and capped.
/// Rows past <see cref="SiteSettings.ErrorLogRetentionDays"/> (0 keeps them forever) are pruned at most once an hour.
/// </summary>
public sealed class ErrorLog(IMySqlDb db, ISiteSettingsService settings, TimeProvider time, ILogger<ErrorLog>? logger = null)
{
    private const int MaxMessage = 2000;
    private const int MaxDetail = 8000;
    private long _lastPruneTicks;

    public async Task RecordAsync(Exception ex, string traceId, string source, HttpContext? context, CancellationToken ct)
    {
        try
        {
            var request = context?.Request;
            var now = time.GetUtcNow().UtcDateTime;
            // Keep no more than the request log does: query strings only while the owner keeps them there.
            var keepQuery = request is not null && (await settings.GetAsync(CancellationToken.None)).RequestLogQueryStrings;
            await db.ExecuteAsync(
                "INSERT INTO error_log (utc, trace_id, source, method, path, query, user_id, ip, exception_type, message, detail) "
                    + "VALUES (@now, @traceId, @source, @method, @path, @query, @userId, @ip, @type, @message, @detail)",
                new
                {
                    now,
                    traceId,
                    source = Cap(source, 200),
                    method = request?.Method,
                    path = Cap(request is null ? null : SensitivePaths.Redact(request.PathBase.Add(request.Path).Value), 500),
                    query = keepQuery ? Cap(RequestLogMiddleware.RedactQuery(request!.QueryString.Value), 1000) : null,
                    userId = context is null ? null : RequestLogMiddleware.Who(context.User).UserId,
                    ip = context is null ? null : ClientIp.Of(context),
                    type = Cap(ex.GetType().FullName ?? ex.GetType().Name, 200),
                    message = Cap(Redact.Text(ex.Message), MaxMessage),
                    detail = Cap(Redact.Text(ex.ToString()), MaxDetail),
                },
                CancellationToken.None
            );
            await PruneAsync(now);
        }
        catch (Exception writeError)
        {
            logger?.LogWarning(writeError, "Recording error {TraceId} failed", traceId);
        }
    }

    public async Task<KeysetPage<ErrorEntry>> SearchAsync(
        string? traceIdPrefix,
        string? text,
        KeysetRequest request,
        CancellationToken ct
    )
    {
        var where = new List<string>();
        var prefix = string.IsNullOrWhiteSpace(traceIdPrefix) ? null : SqlLike.Escape(traceIdPrefix.Trim().ToLowerInvariant()) + "%";
        var like = string.IsNullOrWhiteSpace(text) ? null : "%" + SqlLike.Escape(text.Trim()) + "%";
        if (prefix is not null)
            where.Add($"trace_id LIKE @prefix {SqlLike.EscapeClause}");
        if (like is not null)
            where.Add(
                $"(message LIKE @like {SqlLike.EscapeClause} OR exception_type LIKE @like {SqlLike.EscapeClause} OR path LIKE @like {SqlLike.EscapeClause})"
            );
        var args = new Dapper.DynamicParameters();
        args.Add("prefix", prefix);
        args.Add("like", like);
        var total = await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM error_log{KeysetRequest.WhereClause(where, null)}", args, ct);
        var (seek, order) = request.Seek("utc", "id", args);
        args.Add("take", request.Take);
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM error_log{KeysetRequest.WhereClause(where, seek)} ORDER BY {order} LIMIT @take",
            args,
            readOnly: true,
            ct: ct
        );
        return request.Finish(rows.Select(r => r.ToEntry()).ToList(), e => KeysetCursor.Format(e.Utc, e.Id)).WithTotal(total);
    }

    public async Task<ErrorEntry?> GetAsync(long id, CancellationToken ct) =>
        (
            await db.QuerySingleOrDefaultAsync<Row>($"SELECT {Columns} FROM error_log WHERE id = @id", new { id }, readOnly: true, ct: ct)
        )?.ToEntry();

    public async Task<IReadOnlyList<ErrorEntry>> ForTraceAsync(string traceId, CancellationToken ct) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM error_log WHERE trace_id = @traceId ORDER BY utc, id",
                new { traceId },
                readOnly: true,
                ct: ct
            )
        )
            .Select(r => r.ToEntry())
            .ToList();

    private async Task PruneAsync(DateTime now)
    {
        var last = Interlocked.Read(ref _lastPruneTicks);
        if (now.Ticks - last < TimeSpan.FromHours(1).Ticks && now.Ticks >= last)
            return;
        if (Interlocked.CompareExchange(ref _lastPruneTicks, now.Ticks, last) != last)
            return;
        var days = (await settings.GetAsync(CancellationToken.None)).ErrorLogRetentionDays;
        if (days <= 0)
            return;
        await db.ExecuteAsync(
            "DELETE FROM error_log WHERE utc < @cutoff",
            new { cutoff = now - TimeSpan.FromDays(days) },
            CancellationToken.None
        );
    }

    private const string Columns =
        "id AS Id, utc AS Utc, trace_id AS TraceId, source AS Source, method AS Method, path AS Path, query AS Query, "
        + "user_id AS UserId, ip AS Ip, exception_type AS ExceptionType, message AS Message, detail AS Detail";

    private static string? Cap(string? s, int max) =>
        s is null ? null
        : s.Length <= max ? s
        : s[..max];

    private sealed class Row
    {
        public long Id { get; set; }
        public DateTime Utc { get; set; }
        public string TraceId { get; set; } = "";
        public string Source { get; set; } = "";
        public string? Method { get; set; }
        public string? Path { get; set; }
        public string? Query { get; set; }
        public long? UserId { get; set; }
        public string? Ip { get; set; }
        public string ExceptionType { get; set; } = "";
        public string Message { get; set; } = "";
        public string Detail { get; set; } = "";

        public ErrorEntry ToEntry() =>
            new(
                Id,
                DateTime.SpecifyKind(Utc, DateTimeKind.Utc),
                TraceId,
                Source,
                Method,
                Path,
                Query,
                UserId,
                Ip,
                ExceptionType,
                Message,
                Detail
            );
    }
}
