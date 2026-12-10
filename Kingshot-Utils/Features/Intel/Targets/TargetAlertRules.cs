using System.Globalization;
using Kingshot_Utils.Features.Intel.Changes;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>A target as the alert matcher reads it: who it follows, and the member's own alert rules (<c>alert_pct</c>, <c>alert_mask</c>).</summary>
public sealed record AlertTarget(long Id, long UserId, TargetKind Kind, string Key, long? Uid, long? Aid, int? Kid, decimal? AlertPct, int AlertMask, DateTime? CreatedUtc = null);

/// <summary>A member's alert rules for one target, as the edit sheet shows them. <see cref="Pct"/> null means the site default.</summary>
public sealed record TargetAlertSetting(decimal? Pct, int Mask)
{
    public static TargetAlertSetting Default { get; } = new(null, 0);
}

/// <summary>
/// The rules of spec S4 §6.3 that decide whether a change is an alert for a target, with no database. The numbers come from the settings
/// (<c>targets.alert_pct_default</c>, <c>targets.alert_min_power</c>); a target's own percent replaces the default.
/// </summary>
public static class TargetAlertRules
{
    /// <summary>The alert-kind bit when the stored change is an alert for the target, else 0. Entity, kind, the target's mask and the thresholds are all checked here.</summary>
    public static int Evaluate(AlertTarget target, ChangeEventRow e, decimal pctDefault, long minPower)
    {
        var kind = TargetAlertKinds.OfEvent(e.Kind);
        if (kind == 0 || !TargetAlertKinds.Allows(target.AlertMask, kind) || !Concerns(target, e, kind))
            return 0;
        switch (kind)
        {
            case TargetAlertKinds.PowerMove:
                var pct = target.AlertPct ?? pctDefault;
                return e.Pct is { } p && e.Delta is { } d && Math.Abs(p) >= pct && Math.Abs(d) >= minPower ? kind : 0;
            case TargetAlertKinds.PowerSwing:
                // The detector already applied the alliance swing thresholds; a member's own percent narrows them, the site default does not.
                return target.AlertPct is { } own && (e.Pct is not { } sp || Math.Abs(sp) < own) ? 0 : kind;
            default:
                return kind;
        }
    }

    /// <summary>The alert-kind bit of a kingdom power move between two daily snapshots, else 0 (spec: <c>abs(pct) &gt;= alert_pct</c>).</summary>
    public static int EvaluateKingdomMove(AlertTarget target, decimal pct, decimal pctDefault) =>
        target.Kind == TargetKind.Kingdom && TargetAlertKinds.Allows(target.AlertMask, TargetAlertKinds.PowerSwing) && Math.Abs(pct) >= (target.AlertPct ?? pctDefault)
            ? TargetAlertKinds.PowerSwing
            : 0;

    /// <summary><c>delta / previous * 100</c> to two decimals; null when there is no baseline.</summary>
    public static decimal? Pct(long previous, long current) => previous > 0 ? Math.Round((current - previous) * 100m / previous, 2, MidpointRounding.AwayFromZero) : null;

    /// <summary>Does this change concern this target at all (spec §6.3: player by uid, alliance by aid, transfer also reaches kingdoms of either side)?</summary>
    private static bool Concerns(AlertTarget t, ChangeEventRow e, int kind)
    {
        if (e.EntityKind == ChangeKinds.Player)
        {
            if (t.Kind == TargetKind.Player)
                return t.Uid is { } uid && uid == e.EntityId;
            return t.Kind == TargetKind.Kingdom && kind == TargetAlertKinds.Transfer && t.Kid is { } kid && (Kingdom(e.ValueFrom) == kid || Kingdom(e.ValueTo) == kid);
        }

        return e.EntityKind == ChangeKinds.Alliance && t.Kind == TargetKind.Alliance && t.Aid is { } aid && aid == e.EntityId;
    }

    /// <summary>A transfer's kingdom number from its stored from/to text.</summary>
    public static int? Kingdom(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Arabic-Indic (٠-٩) and Persian (۰-۹) digits as ASCII, so a number typed on an Arabic keyboard reads the same.</summary>
    private static string AsciiDigits(string s) =>
        string.Create(
            s.Length,
            s,
            static (span, src) =>
            {
                for (var i = 0; i < src.Length; i++)
                {
                    var c = src[i];
                    span[i] = c is >= '\u0660' and <= '\u0669' ? (char)('0' + (c - '\u0660')) : c is >= '\u06F0' and <= '\u06F9' ? (char)('0' + (c - '\u06F0')) : c;
                }
            }
        );

    /// <summary>
    /// A percent typed on the edit sheet (Arabic digits, the Arabic decimal mark and percent sign are accepted). Blank is "use the site default" (ok, null); a number is read with "." or "," as the decimal mark and must
    /// lie between the site's smallest and largest allowed percent.
    /// </summary>
    public static (bool Ok, decimal? Value) ParsePct(string? text, decimal min, decimal max)
    {
        var t = AsciiDigits((text ?? "").Trim()).TrimEnd('%', '\u066A').Trim().Replace(',', '.').Replace('\u066B', '.').Replace('\u060C', '.');
        if (t.Length == 0)
            return (true, null);
        if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v < min || v > max)
            return (false, null);
        return (true, Math.Round(v, 2, MidpointRounding.AwayFromZero));
    }
}
