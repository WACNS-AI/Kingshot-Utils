using System.Globalization;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Quota;

/// <summary>A change about to be saved, as the planner should see it: a whole replacement <see cref="SiteSettings"/> and/or catalog values (typed as the catalog types them).</summary>
public sealed record SettingsChange(SiteSettings? Site = null, IReadOnlyDictionary<string, object>? Settings = null)
{
    public QuotaPlanOverrides ToOverrides() => new(Site, Settings);
}

/// <summary>One feature the change adds calls for: what it adds on each kind of day and the lines it would run.</summary>
public sealed record QuotaCheckItem(IQuotaConsumer Consumer, double AddedNormal, double AddedKvkPrep, bool TurnedOn, IReadOnlyList<QuotaLineCost> Lines);

/// <summary>
/// The result of checking a change against the plan (§4.2): <see cref="Before"/> and <see cref="After"/> are the totals of the same scenario (the worse one
/// after the change). <see cref="NeedsPanel"/>: the change adds calls, so the owner confirms first. <see cref="RequiresOverride"/>: the plan ends up Over.
/// </summary>
public sealed record QuotaCheck(
    string FeatureKey,
    bool TurnOn,
    bool Known,
    IReadOnlyList<QuotaCheckItem> Items,
    QuotaTotals Before,
    QuotaTotals After,
    IReadOnlyList<QuotaFinding> Findings
)
{
    public const double MinAddedCalls = 0.5;

    public QuotaVerdict Verdict => After.Verdict;
    public bool NeedsPanel => Items.Count > 0;
    public bool RequiresOverride => NeedsPanel && After.Verdict == QuotaVerdict.Over;
    public bool CapacityKnown => After.Capacity > 0;
    public bool TurnsSomethingOn => Items.Any(i => i.TurnedOn);
}

public interface IQuotaGate
{
    /// <summary>The plan with one feature switched on or off (and any other pending changes), against the plan as it is stored. Nothing is saved.</summary>
    Task<QuotaCheck> CheckSwitchAsync(string featureKey, bool turnOn, SettingsChange pending, CancellationToken ct);

    /// <summary>The same for a change that names no feature: every feature whose calls grow because of it is listed (an interval lowered, a limit raised).</summary>
    Task<QuotaCheck> CheckChangeAsync(SettingsChange pending, CancellationToken ct);

    /// <summary>
    /// What a form post calls before it saves: null when the save may go on (no calls added, the owner confirmed with <c>quotaConfirm=1</c>, or
    /// the plan is Over and the owner posted <c>overrideQuota=1</c>, which is written to the audit log); otherwise the check to show.
    /// The gate never saves or disables anything itself.
    /// </summary>
    Task<QuotaCheck?> GuardAsync(HttpContext http, SettingsChange pending, CancellationToken ct);
}

public sealed class QuotaGate(IQuotaPlanner planner, AuditLog audit) : IQuotaGate
{
    public const string ConfirmField = "quotaConfirm";
    public const string OverrideField = "overrideQuota";
    public const string AuditAction = "quota.override";

    public async Task<QuotaCheck> CheckSwitchAsync(string featureKey, bool turnOn, SettingsChange pending, CancellationToken ct)
    {
        var before = await planner.BuildAsync(null, null, ct).ConfigureAwait(false);
        var after = await planner.BuildAsync(new Dictionary<string, bool> { [featureKey] = turnOn }, pending.ToOverrides(), ct).ConfigureAwait(false);
        return Compare(before, after, featureKey, turnOn, onlyFeature: featureKey);
    }

    public async Task<QuotaCheck> CheckChangeAsync(SettingsChange pending, CancellationToken ct)
    {
        var before = await planner.BuildAsync(null, null, ct).ConfigureAwait(false);
        var after = await planner.BuildAsync(null, pending.ToOverrides(), ct).ConfigureAwait(false);
        return Compare(before, after, "", true, onlyFeature: null);
    }

    public async Task<QuotaCheck?> GuardAsync(HttpContext http, SettingsChange pending, CancellationToken ct)
    {
        var check = await CheckChangeAsync(pending, ct).ConfigureAwait(false);
        if (!check.NeedsPanel)
            return null;
        var form = http.Request.HasFormContentType ? http.Request.Form : null;
        var confirmed = form is not null && form[ConfirmField] == "1";
        var overridden = form is not null && form[OverrideField] == "1";
        if (check.RequiresOverride)
        {
            if (!overridden)
                return check;
            var features = string.Join(',', check.Items.Select(i => i.Consumer.FeatureKey));
            var percent = check.After.Percent is { } p ? Math.Round(p).ToString("0", CultureInfo.InvariantCulture) + "%" : "unknown";
            await audit.WriteAsync(http, AuditAction, features.Length > 200 ? features[..200] : features, "plan " + percent + ", " + check.After.Verdict).ConfigureAwait(false);
            return null;
        }

        return confirmed ? null : check;
    }

    /// <summary>The pure comparison of two plans (public for tests). <paramref name="onlyFeature"/> limits the items to one feature.</summary>
    public static QuotaCheck Compare(QuotaPlan before, QuotaPlan after, string featureKey, bool turnOn, string? onlyFeature)
    {
        // Requested work only: a line that fills whatever room is left (the auto-scaled crawler) grows when another feature frees room, which is not added work.
        static double Now(QuotaConsumerPlan c, QuotaScenario s) =>
            c.Enabled && !c.Consumer.Informational ? c.For(s).Lines.Where(l => !l.Line.FillsRemaining).Sum(l => l.Charged) : 0;

        var items = new List<QuotaCheckItem>();
        var known = false;
        foreach (var a in after.Consumers)
        {
            if (onlyFeature is not null && a.Consumer.FeatureKey != onlyFeature)
                continue;
            known = true;
            var b = before.Consumers.FirstOrDefault(c => c.Consumer.FeatureKey == a.Consumer.FeatureKey);
            var addedNormal = Now(a, QuotaScenario.NormalDay) - (b is null ? 0 : Now(b, QuotaScenario.NormalDay));
            var addedPrep = Now(a, QuotaScenario.KvkPrepDay) - (b is null ? 0 : Now(b, QuotaScenario.KvkPrepDay));
            if (Math.Max(addedNormal, addedPrep) < QuotaCheck.MinAddedCalls)
                continue;
            var lines = (addedPrep >= addedNormal ? a.KvkPrep : a.Normal).Lines.Where(l => l.Charged > 0).ToList();
            items.Add(new QuotaCheckItem(a.Consumer, Math.Max(0, addedNormal), Math.Max(0, addedPrep), b is null || !b.Enabled, lines));
        }

        // The same scenario on both sides, the one that is worse after the change.
        var afterTotals = after.Worst;
        var beforeTotals = before.For(afterTotals.Scenario);
        var featureKeys = items.Select(i => i.Consumer.FeatureKey).ToHashSet();
        var findings = afterTotals
            .Findings.Where(f => f.Level > QuotaVerdict.Fits && (f.FeatureKey is null ? true : featureKeys.Contains(f.FeatureKey)))
            .ToList();
        return new QuotaCheck(featureKey, turnOn, known, items, beforeTotals, afterTotals, findings);
    }
}
