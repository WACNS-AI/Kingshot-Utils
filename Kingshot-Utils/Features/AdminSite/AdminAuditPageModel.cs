using Kingshot_Utils.Audit;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.AdminSite;

public sealed record AdminAuditPageModel(
    KeysetPage<AuditEntry> Page,
    AuditQuery Query,
    IReadOnlyList<string> Actions,
    int RetentionDays,
    string? Done,
    string? Error,
    string? From,
    string? To
);
