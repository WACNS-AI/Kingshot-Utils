using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.AdminSite;

public sealed record AdminSiteLogPageModel(
    KeysetPage<SiteRequest> Page,
    SiteRequestFilter Filter,
    IReadOnlyList<SiteOutcomeCount> Last24Hours,
    bool Enabled,
    int RetentionDays,
    int BodyChars,
    string? Done,
    string? Error
);
