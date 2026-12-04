using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Site;

namespace Kingshot_Utils.Features.AdminSite;

public sealed record AdminSiteLogPageModel(
    IReadOnlyList<SiteRequest> Rows,
    int Total,
    int Page,
    SiteRequestFilter Filter,
    IReadOnlyList<SiteOutcomeCount> Last24Hours,
    bool Enabled,
    int RetentionDays,
    int BodyChars,
    string? Done,
    string? Error
)
{
    public int Pages => Math.Max(1, (Total + SiteRequestLog.PageSize - 1) / SiteRequestLog.PageSize);
}
