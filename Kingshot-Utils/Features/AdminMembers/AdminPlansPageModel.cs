using Kingshot_Utils.Accounts;

namespace Kingshot_Utils.Features.AdminMembers;

public sealed record AdminPlansPageModel(
    IReadOnlyList<Plan> Plans,
    IReadOnlyList<string> Errors,
    int? ErrorPlanId,
    Plan? NewPlan,
    string? Done
);
