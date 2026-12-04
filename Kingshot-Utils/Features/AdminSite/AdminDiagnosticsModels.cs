using Kingshot_Utils.Diagnostics;

namespace Kingshot_Utils.Features.AdminSite;

public sealed record AdminErrorsPageModel(
    IReadOnlyList<ErrorEntry> Rows,
    int Total,
    int Page,
    string? Ref,
    string? Text,
    int RetentionDays,
    string? Done,
    string? Error
)
{
    public int Pages => Math.Max(1, (Total + ErrorLog.PageSize - 1) / ErrorLog.PageSize);
}

public sealed record AdminLogsPageModel(
    IReadOnlyList<AppLogEntry> Rows,
    int Total,
    int Page,
    string? Level,
    string? Category,
    string? Ref,
    string? Text,
    int RetentionDays,
    string MinLevel,
    string? Done,
    string? Error
)
{
    public int Pages => Math.Max(1, (Total + AppLogStore.PageSize - 1) / AppLogStore.PageSize);
}

/// <summary>One thing recorded under a trace: a request, an error, a log line or an audit row.</summary>
public sealed record TraceItem(DateTime Utc, string Kind, string Title, string? Detail, string? Link);

public sealed record AdminTracePageModel(string TraceId, IReadOnlyList<TraceItem> Items);
