using Kingshot_Utils.Audit;

namespace Kingshot_Utils.Features.AdminSite;

public sealed record AdminAuditPageModel(
    AuditPage Page,
    AuditQuery Query,
    IReadOnlyList<string> Actions,
    int RetentionDays,
    string? Done,
    string? Error,
    string? From,
    string? To
);
