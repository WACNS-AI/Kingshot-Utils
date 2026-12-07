using Kingshot_Utils.Features.Eligibility;

namespace Kingshot_Utils.Components;

/// <summary>
/// One line of "why this button is off". <see cref="Key"/> is a resource key; <see cref="Arg"/> fills its <c>{0}</c> (a resource
/// key itself when <see cref="ArgIsKey"/>). <see cref="Source"/> is the S1 reason it came from, so <see cref="ActionVm.ReasonOverrides"/>
/// can swap its text; data-state reasons (not registered, run active, ...) have no source.
/// </summary>
public sealed record ActionReason(string Key, string? Arg = null, bool ArgIsKey = false, EligibilityReason? Source = null)
{
    /// <summary>The line for an eligibility refusal: <c>Eligibility.Reason.&lt;reason&gt;</c> with the decision's argument.</summary>
    public static ActionReason From(EligibilityReason reason, EligibilityDecision decision) =>
        new($"Eligibility.Reason.{reason}", decision.ArgFor(reason).ToString(System.Globalization.CultureInfo.InvariantCulture), false, reason);
}

/// <summary>
/// One action with its allowed state and the reasons it is off (F2), drawn by <c>K/_ActionWithReason</c>. Allowed: a normal form
/// post to <see cref="FormAction"/> with <see cref="Fields"/> as hidden inputs. Not allowed: a focusable button that does nothing,
/// described by the first reason, with "and N more" and a link for <see cref="NextStep"/>. <see cref="ReasonOverrides"/> maps an
/// S1 reason to the resource key shown instead of <c>Eligibility.Reason.&lt;reason&gt;</c>; each caller passes its own map.
/// </summary>
public sealed record ActionVm(
    string Label,
    string FormAction,
    bool Allowed,
    IReadOnlyList<ActionReason> Reasons,
    EligibilityStep NextStep,
    IReadOnlyDictionary<string, string>? Fields = null,
    IReadOnlyDictionary<EligibilityReason, string>? ReasonOverrides = null,
    string? Id = null,
    string? Hint = null,
    string ReturnUrl = "/gift-codes",
    string? ButtonKind = null,
    string? DataAttr = null
)
{
    /// <summary>The resource key and argument the reason line shows for <paramref name="reason"/> (override first).</summary>
    public (string Key, string? Arg, bool ArgIsKey) TextOf(ActionReason reason) =>
        reason.Source is { } s && ReasonOverrides is not null && ReasonOverrides.TryGetValue(s, out var key)
            ? (key, reason.Arg, reason.ArgIsKey)
            : (reason.Key, reason.Arg, reason.ArgIsKey);

    /// <summary>An allowed action.</summary>
    public static ActionVm On(string label, string formAction, IReadOnlyDictionary<string, string>? fields = null, string? id = null, string? hint = null, string? buttonKind = null, string? dataAttr = null) =>
        new(label, formAction, true, [], EligibilityStep.None, fields, null, id, hint, "/gift-codes", buttonKind, dataAttr);

    /// <summary>The action for an S1 decision plus data-state reasons that follow its own (all must be clear for the action to be on).</summary>
    public static ActionVm For(
        string label,
        string formAction,
        EligibilityDecision decision,
        IReadOnlyList<ActionReason>? dataReasons = null,
        IReadOnlyDictionary<string, string>? fields = null,
        IReadOnlyDictionary<EligibilityReason, string>? overrides = null,
        string? id = null,
        string? hint = null,
        string returnUrl = "/gift-codes",
        string? buttonKind = null,
        string? dataAttr = null
    )
    {
        var reasons = decision.Reasons.Select(r => ActionReason.From(r, decision)).Concat(dataReasons ?? []).ToList();
        // An eligibility next step leads; with only data-state reasons there is nothing to fix on the account.
        var step = decision.Allowed ? EligibilityStep.None : decision.NextStep;
        return new ActionVm(label, formAction, reasons.Count == 0, reasons, step, fields, overrides, id, hint, returnUrl, buttonKind, dataAttr);
    }
}
