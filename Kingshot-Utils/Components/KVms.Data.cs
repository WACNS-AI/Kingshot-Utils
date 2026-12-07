using System.Globalization;
using System.Text;

namespace Kingshot_Utils.Components;

/// <summary>
/// A stat tile: <see cref="Label"/>, the one <see cref="Value"/> (already formatted, shown as text), an optional
/// <see cref="Delta"/> note with its <see cref="DeltaSign"/> (-1 down, 0 flat, 1 up) and an optional <see cref="Spark"/> series
/// drawn as a small line.
/// </summary>
public sealed record KStatVm(string Label, string Value, string? Delta, int DeltaSign, IReadOnlyList<double>? Spark);

/// <summary>
/// A list row that is one link to <see cref="Href"/>. <see cref="TransitionKey"/> names the shared element for view transitions.
/// <see cref="MetaHtml"/> is the line under the title when it carries markup (an isolated tag, say); the caller encodes it, and it
/// wins over <see cref="Meta"/>.
/// </summary>
public sealed record KRowVm(string Href, KAvatarVm? Avatar, string Title, string? Meta, string? Trailing, string? TransitionKey, Microsoft.AspNetCore.Html.IHtmlContent? MetaHtml = null, string? TrailingLabel = null);

/// <summary>A notice. <see cref="Kind"/> is info, warn, error or success; error is read out at once, the others politely. <see cref="LinkLabel"/> names the link (null reads "Details").</summary>
public sealed record KNoticeVm(string Kind, string Text, string? Href, string? LinkLabel = null);

/// <summary>A second link under an empty state's main action.</summary>
public sealed record KEmptyLink(string Href, string Label);

/// <summary>
/// An empty state: a title, an optional line of help and the next step (link and label together). Every empty state offers a next
/// step (EmptyStateNextStepTests): a link, or instead of one <see cref="RefreshResourceKey"/>, which makes the action a button that asks
/// the site to read that resource again (POST /refresh, back to this page). <see cref="SmallPrint"/> is a quiet last line;
/// <see cref="Second"/> is an extra link for a visitor who can do more (an officer).
/// </summary>
public sealed record KEmptyVm(
    string Title,
    string? Body,
    string? ActionHref,
    string? ActionLabel,
    string? RefreshResourceKey = null,
    string? SmallPrint = null,
    KEmptyLink? Second = null
);

/// <summary>Draws a sparkline: the points of the line for a series, worked out on the server so no script is needed.</summary>
public static class KSpark
{
    private const double Pad = 2;

    /// <summary>
    /// The <c>points</c> attribute of an SVG polyline for <paramref name="values"/> in a <paramref name="width"/> by
    /// <paramref name="height"/> box: the first value at the start, the last at the end, the highest at the top (two units of
    /// padding keep the stroke inside the box). A single value or a flat series is a level line across the middle; an empty
    /// series is an empty string. Numbers always use a dot.
    /// </summary>
    public static string Points(IReadOnlyList<double> values, int width, int height)
    {
        if (values.Count == 0)
            return "";
        var min = values.Min();
        var max = values.Max();
        var span = max - min;
        var sb = new StringBuilder();
        // One value has no neighbour to the right: it is drawn as a level line across the whole box.
        var count = Math.Max(values.Count, 2);
        for (var i = 0; i < count; i++)
        {
            var value = values[Math.Min(i, values.Count - 1)];
            var x = (double)width * i / (count - 1);
            var y = span <= 0 ? height / 2.0 : Pad + (max - value) / span * (height - 2 * Pad);
            if (i > 0)
                sb.Append(' ');
            sb.Append(Fmt(x)).Append(',').Append(Fmt(y));
        }
        return sb.ToString();
    }

    private static string Fmt(double n) => Math.Round(n, 1, MidpointRounding.AwayFromZero).ToString("0.#", CultureInfo.InvariantCulture);
}

/// <summary>
/// A pass card: a player's or an alliance's identity card. <see cref="Kind"/> is "player" or "alliance"; <see cref="Title"/> the
/// name, <see cref="Tag"/> the alliance tag, <see cref="Kid"/> the kingdom, the headline is one labelled value (already formatted),
/// <see cref="PageUrl"/> the page the QR code and the share button point at (a site path or an absolute URL), and
/// <see cref="VtKey"/> names the shared element for view transitions.
/// </summary>
public sealed record KPassVm(string Kind, string Title, string? Tag, int? Kid, string? AvatarUrl, string HeadlineLabel, string HeadlineValue, string PageUrl, string? VtKey);
