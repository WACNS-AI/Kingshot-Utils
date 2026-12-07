using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminMembers;

public sealed record AdminUsersPageModel(
    UserPage Users,
    IReadOnlyList<Plan> Plans,
    string? Query,
    string? Done,
    string? Error,
    long? ViewerUserId,
    bool ViewerIsOwnerAccount,
    DateTime NowUtc,
    SiteSettings Settings,
    Kingshot_Utils.Admin.ManagerSwitches Manager
);
