using System.Globalization;
using System.Text;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Troops;
using Kingshot_Utils.Localization;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Intel.Profile;

/// <summary>The words of the profile that are built from typed values: a verdict line and a change sentence. Every wording is a resource, English and Arabic.</summary>
public static class ProfileText
{
    /// <summary>A number the way the page prints it: short form from 10,000 up ("84M"), exact below, with its sign when asked.</summary>
    public static string Compact(IStringLocalizer l, long value, bool signed = false)
    {
        var text = NumberHtmlExtensions.CompactText(value, (key, number) => l[key, number].Value) ?? NumberHtmlExtensions.Exact(value);
        return signed && value > 0 ? "+" + text : text;
    }

    /// <summary>A day as "3 Dec" in the visitor's culture (never the year: the feed groups by day and the dates are recent).</summary>
    public static string DayText(DateOnly day) => day.ToString("d MMM", CultureInfo.CurrentCulture);

    /// <summary>
    /// A verdict line: the resource named by <see cref="Verdict.TextKey"/> with each <c>{name}</c> replaced by the typed argument, formatted for
    /// the visitor (numbers with the page's separators, dates as day and month). A missing argument leaves an empty string, never "{name}".
    /// </summary>
    public static string Verdict(IStringLocalizer l, Verdict v)
    {
        var template = l[v.TextKey];
        if (template.ResourceNotFound)
            return "";
        var text = template.Value;
        var sb = new StringBuilder(text.Length + 16);
        for (var i = 0; i < text.Length; i++)
        {
            var open = text[i];
            if (open != '{')
            {
                sb.Append(open);
                continue;
            }

            var close = text.IndexOf('}', i + 1);
            if (close < 0)
            {
                sb.Append(open);
                continue;
            }

            var name = text[(i + 1)..close];
            sb.Append(v.Args.TryGetValue(name, out var arg) ? Arg(arg) : "");
            i = close;
        }

        return sb.ToString();
    }

    private static string Arg(object? value) =>
        value switch
        {
            null => "",
            DateOnly d => DayText(d),
            double x => x.ToString("0.#", NumberHtmlExtensions.DisplayFormat()),
            decimal x => x.ToString("0.#", NumberHtmlExtensions.DisplayFormat()),
            long x => x.ToString("N0", NumberHtmlExtensions.DisplayFormat()),
            int x => x.ToString("N0", NumberHtmlExtensions.DisplayFormat()),
            _ => Convert.ToString(value, CultureInfo.CurrentCulture) ?? "",
        };

    /// <summary>One troop chip: "Infantry T11 · TG3" (the same words as <c>Intel/_TroopBadges</c>).</summary>
    public static string TroopChip(IStringLocalizer l, TroopBadgeVm b)
    {
        var type = l["Troop." + b.Type].Value;
        return (b.Tier, b.Truegold) switch
        {
            ({ } t, { } g) => string.Format(l["Troops.Chip.TierTg"].Value, type, t, g),
            ({ } t, null) => string.Format(l["Troops.Chip.Tier"].Value, type, t),
            (null, { } g) => string.Format(l["Troops.Chip.Tg"].Value, type, g),
            _ => type,
        };
    }

    /// <summary>A name or tag kept in its own direction inside a sentence (a Unicode first-strong isolate), so an English tag in an Arabic line does not scramble the words around it.</summary>
    public static string Iso(string text) => "\u2068" + text + "\u2069";

    /// <summary>A number kept left to right inside a sentence (a left-to-right isolate), so signs and digits keep their order in Arabic.</summary>
    public static string Ltr(string text) => "\u2066" + text + "\u2069";

    /// <summary>The sentence of a player change event (spec S4 §4.3). Names, tags and numbers come wrapped in direction isolates; the row draws the text as is.</summary>
    public static string PlayerChange(IStringLocalizer l, ChangeEventVm e)
    {
        var pct = e.Pct is { } p ? Ltr(Math.Abs(Math.Round(p, 1)).ToString("0.#", NumberHtmlExtensions.DisplayFormat()) + "%") : "";
        var delta = e.Delta is { } d ? Ltr(Compact(l, d, signed: true)) : "";
        string Name(string? value) => string.IsNullOrEmpty(value) ? "" : Iso(value);
        var sentence = e.Kind switch
        {
            ChangeKinds.PowerUp => l["Change.Player.PowerUp", pct, delta].Value,
            ChangeKinds.PowerDown => l["Change.Player.PowerDown", pct, delta].Value,
            ChangeKinds.KillsJump => l["Change.Player.KillsJump", pct, delta].Value,
            ChangeKinds.TcUp => l["Change.Player.TcUp", Ltr(e.To ?? "")].Value,
            ChangeKinds.Rename => l["Change.Player.Rename", Name(e.From), Name(e.To)].Value,
            ChangeKinds.AllianceJoin => l["Change.Player.AllianceJoin", Name(e.To)].Value,
            ChangeKinds.AllianceLeave => l["Change.Player.AllianceLeave", Name(e.From)].Value,
            ChangeKinds.AllianceMove => l["Change.Player.AllianceMove", Name(e.From), Name(e.To)].Value,
            ChangeKinds.Transfer => l["Change.Player.Transfer", Ltr(e.To ?? "")].Value,
            ChangeKinds.MovedCity => l["Change.Player.MovedCity"].Value,
            _ => "",
        };
        // An anomaly power move says what it may be, in the same neutral words as the verdict line.
        if (sentence.Length > 0 && e.Severity >= ChangeKinds.Anomaly && e.Kind is ChangeKinds.PowerUp or ChangeKinds.PowerDown)
            sentence += " " + l[e.Kind == ChangeKinds.PowerDown ? "Change.Hint.Drop" : "Change.Hint.Jump"].Value;
        return sentence;
    }

    /// <summary>The tone of a row (the icon tile colour): good, warn or neutral.</summary>
    public static string Tone(ChangeEventVm e) =>
        e.Kind switch
        {
            ChangeKinds.PowerUp or ChangeKinds.KillsJump or ChangeKinds.TcUp => "good",
            ChangeKinds.PowerDown => "warn",
            _ => e.Severity >= ChangeKinds.Anomaly ? "warn" : "neutral",
        };

    /// <summary>The icon family of a row: <c>up</c>, <c>down</c>, <c>level</c>, <c>name</c>, <c>alliance</c>, <c>move</c>.</summary>
    public static string Icon(ChangeEventVm e) =>
        e.Kind switch
        {
            ChangeKinds.PowerUp or ChangeKinds.KillsJump => "up",
            ChangeKinds.PowerDown => "down",
            ChangeKinds.TcUp => "level",
            ChangeKinds.Rename => "name",
            ChangeKinds.AllianceJoin or ChangeKinds.AllianceLeave or ChangeKinds.AllianceMove => "alliance",
            _ => "move",
        };

    /// <summary>The group heading of a day: "Today", "Yesterday", or the date.</summary>
    public static string DayHeading(IStringLocalizer l, DateOnly day, DateOnly today) =>
        day == today ? l["Change.Day.Today"].Value
        : day == today.AddDays(-1) ? l["Change.Day.Yesterday"].Value
        : day.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);

    /// <summary>The verdict block: the lines (already limited by the caller), the trend chip and, when the history is too short, one note.</summary>
    public static VerdictLinesVm VerdictLines(IStringLocalizer l, ProfileExtrasVm x)
    {
        var lines = x.Verdicts.Select(v => new VerdictLineVm(Verdict(l, v), VerdictTone(v.Severity))).Where(v => v.Text.Length > 0).ToList();
        var trend = x.Trend == TrendLabel.Unknown ? null : l["Profile.Trend." + x.Trend].Value;
        var tone = x.Trend switch
        {
            TrendLabel.Surging or TrendLabel.Growing => "good",
            TrendLabel.Stalling => "warn",
            TrendLabel.Dropping => "bad",
            _ => "neutral",
        };
        var note = x.InsightStatus == InsightStatus.Thin ? l["Profile.Verdicts.Thin"].Value : null;
        return new VerdictLinesVm(lines, trend, trend is null ? null : tone, note);
    }

    public static string VerdictTone(VerdictSeverity severity) =>
        severity switch
        {
            VerdictSeverity.Good => "good",
            VerdictSeverity.Warn => "warn",
            VerdictSeverity.Bad => "bad",
            _ => "neutral",
        };

    /// <summary>The feed grouped by day, newest first, each row finished (sentence, icon, tone). An event whose kind has no sentence is left out.</summary>
    public static IReadOnlyList<FeedDayGroupVm> FeedGroups(IStringLocalizer l, IReadOnlyList<ChangeEventVm> events, DateOnly today) =>
        events
            .Select(e => (e, text: PlayerChange(l, e)))
            .Where(x => x.text.Length > 0)
            .GroupBy(x => x.e.Day)
            .OrderByDescending(g => g.Key)
            .Select(g => new FeedDayGroupVm(DayHeading(l, g.Key, today), g.Key, g.Select(x => new ChangeRowVm("change-" + x.e.Id.ToString(CultureInfo.InvariantCulture), x.text, Icon(x.e), Tone(x.e), x.e.Day, false)).ToList()))
            .ToList();
}
