using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;

namespace Kingshot_Utils.Features.AdminData;

public sealed record AdminKeysPageModel(
    IReadOnlyList<ApiKeyRecord> Keys,
    IReadOnlyList<ApiKeyHealth> Health,
    ApiKeyUsageSummary Usage,
    UsageCheckStatus Check,
    IReadOnlyList<string> Errors,
    string? Label,
    string? Done,
    IReadOnlyList<ApiKeyAccount> Accounts,
    int? SelectedAccountId
);
