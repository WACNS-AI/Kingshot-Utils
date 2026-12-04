using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminMembers;

public sealed record AdminAccessPageModel(
    IReadOnlyList<AdminAccessFeature> Features,
    IReadOnlyList<Plan> Plans,
    bool RequireSignIn,
    string? Done,
    string? Error
);
