using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminData;

public sealed record AdminUsagePageModel(
    string Range,
    ApiUsageSummary Summary,
    ApiKeyUsageSummary Live,
    UsageCheckStatus Check,
    int BackgroundToday,
    SiteCallsToday SiteToday,
    QuotaForm Form,
    SiteSettings Settings,
    IReadOnlyList<string> Errors,
    string? Done
);
