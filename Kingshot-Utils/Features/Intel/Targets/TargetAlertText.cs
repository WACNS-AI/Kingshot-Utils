using System.Globalization;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Localization;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// The words and the row of one alert (spec S4 §4.1, §6.3). Every sentence is a resource, English and Arabic. Names, tags and numbers are wrapped in
/// direction isolates so an English tag inside an Arabic line keeps its order; the row partial prints the text as is.
/// </summary>
public static class TargetAlertText
{
    public static string Iso(string text) => "\u2068" + text + "\u2069";

    public static string Ltr(string text) => "\u2066" + text + "\u2069";

    private static string Compact(IStringLocalizer l, long value)
    {
        var text = NumberHtmlExtensions.CompactText(value, (key, number) => l[key, number].Value) ?? NumberHtmlExtensions.Exact(value);
        return value > 0 ? "+" + text : text;
    }

    private static string PctText(decimal pct) => Ltr(Math.Abs(Math.Round(pct, 1)).ToString("0.#", NumberHtmlExtensions.DisplayFormat()) + "%");

    /// <summary>"Rustam's power rose by 6.2% (+12M)", "A member joined Wolves", and so on.</summary>
    public static string Sentence(IStringLocalizer l, TargetAlert a)
    {
        var title = Iso(a.Title);
        var c = a.Change;
        string Name(string? v) => string.IsNullOrEmpty(v) ? "" : Iso(v);
        if (c is null)
            return PowerMove(l, title, a.Pct, a.Delta);
        return c.Kind switch
        {
            ChangeKinds.PowerUp or ChangeKinds.PowerDown or ChangeKinds.PowerSwing => PowerMove(l, title, c.Pct, c.Delta),
            ChangeKinds.Rename or ChangeKinds.AllianceRenamed => l["Targets.Alert.Rename", Name(c.From), Name(c.To)].Value,
            ChangeKinds.AllianceJoin => l["Targets.Alert.AllianceJoin", title, Name(c.To)].Value,
            ChangeKinds.AllianceLeave => l["Targets.Alert.AllianceLeave", title, Name(c.From)].Value,
            ChangeKinds.AllianceMove => l["Targets.Alert.AllianceMove", title, Name(c.From), Name(c.To)].Value,
            ChangeKinds.Transfer when a.EntityKind == TargetKind.Kingdom => l["Targets.Alert.TransferKingdom", Ltr(c.From ?? ""), Ltr(c.To ?? "")].Value,
            ChangeKinds.Transfer => l["Targets.Alert.Transfer", title, Ltr(c.From ?? ""), Ltr(c.To ?? "")].Value,
            ChangeKinds.TcUp => l["Targets.Alert.TcUp", title, Ltr(c.To ?? "")].Value,
            ChangeKinds.MemberJoined => l["Targets.Alert.MemberJoined", title].Value,
            ChangeKinds.MemberLeft => l["Targets.Alert.MemberLeft", title].Value,
            _ => l["Targets.Alert.OtherKind", title].Value,
        };

        string PowerMove(IStringLocalizer loc, string who, decimal? pct, long? delta)
        {
            var up = (delta ?? (pct >= 0 ? 1 : -1)) >= 0;
            return loc[up ? "Targets.Alert.PowerUp" : "Targets.Alert.PowerDown", who, pct is { } p ? PctText(p) : "", delta is { } d ? Ltr(Compact(loc, d)) : ""].Value;
        }
    }

    /// <summary>The summary line standing for roster alerts cut by the daily limit: "and 7 more roster changes in Wolves".</summary>
    public static string MoreSentence(IStringLocalizer l, TargetAlert a, int more) =>
        string.Format(CultureInfo.CurrentCulture, l["Targets.Alert.More"].Value, more.ToString("N0", NumberHtmlExtensions.DisplayFormat()), Iso(a.Title));

    public static string Icon(TargetAlert a)
    {
        var up = a.Change is null ? a.Delta >= 0 : a.Change.Delta >= 0;
        return a.Change?.Kind switch
        {
            null or ChangeKinds.PowerUp or ChangeKinds.PowerDown or ChangeKinds.PowerSwing => up ? "up" : "down",
            ChangeKinds.TcUp => "level",
            ChangeKinds.Rename or ChangeKinds.AllianceRenamed => "name",
            ChangeKinds.AllianceJoin or ChangeKinds.AllianceLeave or ChangeKinds.AllianceMove or ChangeKinds.MemberJoined or ChangeKinds.MemberLeft => "alliance",
            _ => "move",
        };
    }

    /// <summary>An anomaly or a fall asks for a look (warn), a rise is good news, the rest is neutral.</summary>
    public static string Tone(TargetAlert a)
    {
        if (a.Severity >= ChangeKinds.Anomaly)
            return "warn";
        return Icon(a) switch
        {
            "up" => "good",
            "down" => "warn",
            _ => "neutral",
        };
    }

    public static ChangeRowVm Row(IStringLocalizer l, TargetAlert a) =>
        new("alert-" + a.Id.ToString(CultureInfo.InvariantCulture), Sentence(l, a), Icon(a), Tone(a), DateOnly.FromDateTime(a.CreatedUtc.UtcDateTime), true);

    public static ChangeRowVm Row(IStringLocalizer l, AlertLine line) =>
        line.IsSummary
            ? new("alert-more-" + line.Alert.Id.ToString(CultureInfo.InvariantCulture), MoreSentence(l, line.Alert, line.More), "alliance", "neutral", DateOnly.FromDateTime(line.Alert.CreatedUtc.UtcDateTime), true)
            : Row(l, line.Alert);
}
