using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminMembers;

public sealed record AdminClaimsPageModel(
    IReadOnlyList<GovernorClaim> Open,
    IReadOnlyList<GovernorClaim> Decided,
    ClaimSettingsForm Form,
    IReadOnlyList<string> Errors,
    string? Done,
    string? Error
);
