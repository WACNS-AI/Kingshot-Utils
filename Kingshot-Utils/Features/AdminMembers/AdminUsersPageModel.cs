using Kingshot_Utils.Accounts;

namespace Kingshot_Utils.Features.AdminMembers;

public sealed record AdminUsersPageModel(
    UserPage Users,
    IReadOnlyList<Plan> Plans,
    string? Query,
    string? Done,
    string? Error,
    long? ViewerUserId,
    bool ViewerIsOwnerAccount,
    DateTime NowUtc
);
