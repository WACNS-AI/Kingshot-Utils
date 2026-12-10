using System.Globalization;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>Markup and wording of the My targets list, kept out of the Razor view (a line starting with a tag inside a code block misparses on this SDK).</summary>
public static class TargetsViewHelpers
{
    /// <summary>The line under a name: kind, kingdom, power and the 7-day change. The change sits in its own ltr isolate so its sign stays in front in Arabic.</summary>
    public static IHtmlContent Meta(IHtmlHelper html, IStringLocalizer l, TargetItem item)
    {
        var s = item.Summary;
        var parts = new List<string> { l["Targets.Kind." + s.Kind].Value };
        if (s.Kind != TargetKind.Kingdom && s.Kid is { } kid)
            parts.Add("#" + kid.ToString(CultureInfo.InvariantCulture));
        if (s.Power is { } power)
            parts.Add(string.Format(CultureInfo.CurrentCulture, l["Targets.Power"].Value, html.CompactPlain(power)));
        var builder = new HtmlContentBuilder();
        builder.Append(string.Join(" · ", parts)).Append(" · ");
        if (s.Delta7 is { } d and not 0)
        {
            var sign = d > 0 ? 1 : -1;
            builder
                .AppendHtml("<bdi dir=\"ltr\" class=\"k-hist-change\" data-sign=\"" + sign.ToString(CultureInfo.InvariantCulture) + "\"><span class=\"k-sr\">")
                .Append(l[sign > 0 ? "K.Stat.Up" : "K.Stat.Down"].Value)
                .AppendHtml("</span>")
                .Append((d > 0 ? "+" : "") + html.CompactPlain(d))
                .AppendHtml("</bdi>");
        }
        else
        {
            builder
                .AppendHtml("<bdi dir=\"ltr\" class=\"k-hist-change\" data-sign=\"0\">")
                .Append(s.Delta7 is null ? l["NotAvailable"].Value : l["Targets.Flat"].Value)
                .AppendHtml("</bdi>");
        }

        return builder;
    }

    /// <summary>"Last change: Power up, 2 days ago", or null when the target has no stored change.</summary>
    public static string? LastChange(IStringLocalizer l, TargetSummary s, DateOnly today)
    {
        if (s.LastChangeKind is not { } kind || s.LastChangeDay is not { } day)
            return null;
        var label = l["Targets.Change." + kind];
        var what = label.ResourceNotFound ? l["Targets.Change.other"].Value : label.Value;
        return string.Format(CultureInfo.CurrentCulture, l["Targets.LastChange"].Value, what, Ago(l, today.DayNumber - day.DayNumber));
    }

    /// <summary>The page of an alert's target, from the kind and key the alert carries (a kingdom number, a governor id, or "kid/TAG").</summary>
    public static string AlertHref(TargetAlert a) =>
        a.EntityKind switch
        {
            TargetKind.Player => "/players/" + Uri.EscapeDataString(a.Key),
            TargetKind.Alliance => "/alliances/" + string.Join("/", a.Key.Split('/', 2).Select(Uri.EscapeDataString)),
            _ => "/kingdoms/" + Uri.EscapeDataString(a.Key),
        };

    /// <summary>What an alert says: the change ("power up, 2 days ago"), or for a kingdom power move the percentage. Words come from resources, numbers are formatted invariantly.</summary>
    public static string AlertLine(IStringLocalizer l, TargetAlert a, DateOnly today)
    {
        if (a.Change is { } change)
        {
            var label = l["Targets.Change." + change.Kind];
            var what = label.ResourceNotFound ? l["Targets.Change.other"].Value : label.Value;
            return string.Format(CultureInfo.CurrentCulture, l["Targets.Alerts.Line"].Value, what, Ago(l, today.DayNumber - change.Day.DayNumber));
        }

        var pct = a.Pct is { } p ? (p > 0 ? "+" : "") + p.ToString("0.##", CultureInfo.InvariantCulture) + "%" : l["NotAvailable"].Value;
        var days = Math.Max(0, today.DayNumber - DateOnly.FromDateTime(a.CreatedUtc.UtcDateTime).DayNumber);
        return string.Format(CultureInfo.CurrentCulture, l["Targets.Alerts.KingdomMove"].Value, pct, Ago(l, days));
    }

    /// <summary>"today", "1 day ago", "5 days ago" in the reader's language (the plural families the notifications already carry).</summary>
    public static string Ago(IStringLocalizer l, int days) =>
        days <= 0 ? l["Targets.Ago.Today"].Value : string.Format(CultureInfo.CurrentCulture, l[Plural.Key("Notify.Ago.Days", days)].Value, days);

    /// <summary>The note's start (cut with an ellipsis when it is long), or null with no note.</summary>
    public static (string Text, bool Cut)? NotePreview(TargetSummary s, int chars) => s.Note is { Length: > 0 } note ? TargetKeys.Preview(note, chars) : null;
}
