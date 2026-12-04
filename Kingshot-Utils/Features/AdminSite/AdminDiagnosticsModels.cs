using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.AdminSite;

public sealed record AdminErrorsPageModel(
    KeysetPage<ErrorEntry> Page,
    string? Ref,
    string? Text,
    int RetentionDays,
    string? Done,
    string? Error
);

public sealed record AdminLogsPageModel(
    KeysetPage<AppLogEntry> Page,
    string? Level,
    string? Category,
    string? Ref,
    string? Text,
    int RetentionDays,
    string MinLevel,
    string? Done,
    string? Error
);

/// <summary>One thing recorded under a trace: a request, an error, a log line or an audit row.</summary>
public sealed record TraceItem(DateTime Utc, string Kind, string Title, string? Detail, string? Link);

public sealed record AdminTracePageModel(string TraceId, IReadOnlyList<TraceItem> Items);
