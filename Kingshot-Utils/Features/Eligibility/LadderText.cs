using Kingshot_Utils.Localization;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Eligibility;

/// <summary>
/// Turns <see cref="IEligibility.DescribeLadderAsync"/> into the "unlocks" lines of <c>K/_VerificationLadder</c> (the keys of
/// <c>VerificationLadderVm.Unlocks</c>), so the ladder text follows the live rules and is never written twice. A rung with no rule
/// is left out, and the ladder shows its resource text instead.
/// </summary>
public static class LadderText
{
    public static IReadOnlyDictionary<string, string> Build(IReadOnlyList<LadderStep> steps, IStringLocalizer<SharedResource> l)
    {
        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var step in steps.Where(s => s.ActionKeys.Count > 0))
        {
            var what = string.Join(l["Eligibility.Ladder.Join"].Value, step.ActionKeys.Select(k => Label(k, l)));
            lines[step.Id] =
                step is { Id: "officer", MinRole: { } role }
                    ? l["Eligibility.Ladder.OfficerUnlocks", what, role].Value
                    : l["Eligibility.Ladder.Unlocks", what].Value;
        }
        return lines;
    }

    /// <summary>The words for an action (<c>Eligibility.Action.&lt;key&gt;</c>); the key itself when a sibling added one without text.</summary>
    public static string Label(string actionKey, IStringLocalizer<SharedResource> l)
    {
        var text = l["Eligibility.Action." + actionKey];
        return text.ResourceNotFound ? actionKey : text.Value;
    }
}
