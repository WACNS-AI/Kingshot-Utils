namespace Kingshot_Utils.Features.Plans;

public sealed record PlansPageModel(
    IReadOnlyList<Plan> Plans,
    int? CurrentPlanId,
    IReadOnlyDictionary<int, IReadOnlyList<string>> PerkKeys
);
