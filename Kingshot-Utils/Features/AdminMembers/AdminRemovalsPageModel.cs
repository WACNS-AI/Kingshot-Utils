using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.SitePages;

namespace Kingshot_Utils.Features.AdminMembers;

public sealed record AdminRemovalsPageModel(
    IReadOnlyList<RemovalRequest> Pending,
    IReadOnlyList<PlayerRemoval> Removed,
    string? Done,
    string? Error
);
