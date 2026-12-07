using Kingshot_Utils.Features.Eligibility;

namespace Kingshot_Utils.Features.AdminMembers;

/// <param name="Missing">Seeded actions that have no row (shown red; callers fail closed on them).</param>
/// <param name="Errors">Error codes of the last failed save (<c>Admin.Eligibility.Error.*</c>).</param>
/// <param name="Attempted">The row as typed in the last failed save, shown again so nothing is lost.</param>
public sealed record AdminEligibilityPageModel(
    IReadOnlyList<EligibilityRule> Rules,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Errors,
    EligibilityRule? Attempted,
    string? Done,
    EligibilityPreviewResult? Preview,
    string PreviewAction,
    string PreviewAs,
    string? PreviewId,
    string? PreviewTarget
);
