using Kingshot_Utils.MightPulse.Keys;

namespace Kingshot_Utils.Features.AdminData;

public sealed record AdminApiAccountsPageModel(
    IReadOnlyList<ApiKeyAccount> Accounts,
    IReadOnlyList<string> Errors,
    string? Done,
    string? Name
);
