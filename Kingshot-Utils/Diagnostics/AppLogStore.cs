using Kingshot_Utils.Data;

namespace Kingshot_Utils.Diagnostics;

public sealed record AppLogEntry(
    long Id,
    DateTime Utc,
    string Level,
    string Category,
    int? EventId,
    string Message,
    string? Exception,
    string? TraceId
);

/// <summary>Reads <c>app_log</c>, newest first, filtered by level, category prefix, trace id prefix and text.</summary>
public sealed class AppLogStore(IMySqlDb db)
{
    public const int PageSize = 100;

    private const string Columns =
        "id AS Id, utc AS Utc, level AS Level, category AS Category, event_id AS EventId, message AS Message, "
        + "exception AS Exception, trace_id AS TraceId";

    public async Task<(IReadOnlyList<AppLogEntry> Rows, int Total)> SearchAsync(
        string? level,
        string? category,
        string? traceIdPrefix,
        string? text,
        int page,
        CancellationToken ct
    )
    {
        var where = new List<string>();
        var args = new Dapper.DynamicParameters();
        if (!string.IsNullOrWhiteSpace(level))
        {
            where.Add("level = @level");
            args.Add("level", level.Trim());
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            where.Add("category LIKE @category");
            args.Add("category", Escape(category.Trim()) + "%");
        }

        if (!string.IsNullOrWhiteSpace(traceIdPrefix))
        {
            where.Add("trace_id LIKE @trace");
            args.Add("trace", Escape(traceIdPrefix.Trim().ToLowerInvariant()) + "%");
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            where.Add("(message LIKE @text OR exception LIKE @text)");
            args.Add("text", "%" + Escape(text.Trim()) + "%");
        }

        page = Math.Max(1, page);
        args.Add("take", PageSize);
        args.Add("skip", (page - 1) * PageSize);
        var clause = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
        var total = await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM app_log{clause}", args, ct);
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM app_log{clause} ORDER BY utc DESC, id DESC LIMIT @take OFFSET @skip",
            args,
            readOnly: true,
            ct: ct
        );
        return (rows.Select(r => r.ToEntry()).ToList(), (int)total);
    }

    public async Task<IReadOnlyList<AppLogEntry>> ForTraceAsync(string traceId, CancellationToken ct) =>
        (
            await db.QueryAsync<Row>(
                $"SELECT {Columns} FROM app_log WHERE trace_id = @traceId ORDER BY utc, id",
                new { traceId },
                readOnly: true,
                ct: ct
            )
        )
            .Select(r => r.ToEntry())
            .ToList();

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private sealed class Row
    {
        public long Id { get; set; }
        public DateTime Utc { get; set; }
        public string Level { get; set; } = "";
        public string Category { get; set; } = "";
        public int? EventId { get; set; }
        public string Message { get; set; } = "";
        public string? Exception { get; set; }
        public string? TraceId { get; set; }

        public AppLogEntry ToEntry() =>
            new(Id, DateTime.SpecifyKind(Utc, DateTimeKind.Utc), Level, Category, EventId, Message, Exception, TraceId);
    }
}
