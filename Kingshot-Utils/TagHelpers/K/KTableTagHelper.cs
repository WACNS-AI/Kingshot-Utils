using System.Net;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// <c>&lt;k-table caption="Roster" sticky stack-below="640"&gt;</c> with plain <c>thead</c>/<c>tbody</c> rows inside writes an
/// accessible table: a <c>caption</c> (required), <c>scope</c> on every head cell (<c>col</c> in the head, <c>row</c> elsewhere),
/// and on a phone, below <c>stack-below</c> pixels, each row as a card whose cells carry their column's name
/// (<c>data-label</c>, shown by the stylesheet). <c>stack-below</c> is 640 (the default) or 0 for never.
/// <c>sticky</c> keeps the head in view while the page scrolls. The explicit table roles come from <see cref="AddRoles"/>,
/// because stacked rows are <c>display: block</c> and Safari's VoiceOver forgets they were a table otherwise. A table nested
/// inside is not supported; attributes written on the tag (id, class, aria-*) land on the <c>table</c>.
/// </summary>
[HtmlTargetElement("k-table")]
public sealed partial class KTableTagHelper : TagHelper
{
    /// <summary>The stacking widths the stylesheet (40-table.css) has a rule for; 0 never stacks.</summary>
    public static readonly int[] StackWidths = [0, 640];

    [HtmlAttributeName("caption")]
    public string? Caption { get; set; }

    /// <summary>Keeps the caption for screen readers only (a visible heading above the table already says the same).</summary>
    [HtmlAttributeName("caption-hidden")]
    public bool CaptionHidden { get; set; }

    [HtmlAttributeName("sticky")]
    public bool Sticky { get; set; }

    [HtmlAttributeName("stack-below")]
    public int StackBelow { get; set; } = 640;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        if (string.IsNullOrWhiteSpace(Caption))
            throw new InvalidOperationException("<k-table> needs a caption=\"…\": it names the table for screen readers.");
        if (!StackWidths.Contains(StackBelow))
            throw new InvalidOperationException($"stack-below=\"{StackBelow}\" is not one of {string.Join(", ", StackWidths)}.");

        output.TagName = "table";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.PreElement.SetHtmlContent("<div class=\"k-table-wrap" + (Sticky ? " k-table-wrap--sticky" : "") + "\">");
        output.PostElement.SetHtmlContent("</div>");

        var classes = new List<string> { "k-table" };
        if (Sticky)
            classes.Add("k-table--sticky");
        if (StackBelow > 0)
            classes.Add("k-table--stack");
        if (output.Attributes.TryGetAttribute("class", out var own) && own.Value?.ToString() is { Length: > 0 } extra)
            classes.Add(extra);
        output.Attributes.SetAttribute("class", string.Join(' ', classes));
        if (!output.Attributes.ContainsName("role"))
            output.Attributes.SetAttribute("role", "table");

        var inner = (await output.GetChildContentAsync()).GetContent();
        output.Content.SetHtmlContent(
            "<caption class=\"k-table-caption" + (CaptionHidden ? " k-table-caption--sr" : "") + "\">" + HtmlEncoder.Default.Encode(Caption) + "</caption>" + AddRoles(Annotate(inner))
        );
    }

    /// <summary>Writes <c>scope</c> on head cells and <c>data-label</c> (the column's name) on body cells, keeping any the markup already has.</summary>
    internal static string Annotate(string html)
    {
        var labels = ColumnLabels(html);
        var inHead = false;
        var column = 0;
        return Tag()
            .Replace(
                html,
                m =>
                {
                    var name = m.Groups["name"].Value.ToLowerInvariant();
                    if (m.Groups["close"].Success)
                    {
                        if (name == "thead")
                            inHead = false;
                        return m.Value;
                    }
                    var attributes = m.Groups["attrs"].Value;
                    switch (name)
                    {
                        case "thead":
                            inHead = true;
                            return m.Value;
                        case "tbody" or "tfoot":
                            inHead = false;
                            return m.Value;
                        case "tr":
                            column = 0;
                            return m.Value;
                    }
                    var added = "";
                    if (name == "th" && !Has("scope", attributes))
                        added = $" scope=\"{(inHead ? "col" : "row")}\"";
                    else if (name == "td" && !inHead && !Has("data-label", attributes) && column < labels.Count && labels[column].Length > 0)
                        added = $" data-label=\"{HtmlEncoder.Default.Encode(labels[column])}\"";
                    column += Span(attributes);
                    return $"<{m.Groups["name"].Value}{added}{attributes}>";
                }
            );
    }

    /// <summary>The text of each column's head, from the last row of the first thead; a head cell with colspan covers that many columns (the extra ones are empty).</summary>
    private static List<string> ColumnLabels(string html)
    {
        var labels = new List<string>();
        if (Head().Match(html) is not { Success: true } head)
            return labels;
        var rows = Row().Matches(head.Groups["body"].Value);
        if (rows.Count == 0)
            return labels;
        foreach (Match cell in HeadCell().Matches(rows[^1].Groups["body"].Value))
        {
            var text = WebUtility.HtmlDecode(Markup().Replace(cell.Groups["body"].Value, " "));
            labels.Add(Spaces().Replace(text, " ").Trim());
            for (var i = 1; i < Span(cell.Groups["attrs"].Value); i++)
                labels.Add("");
        }
        return labels;
    }

    private static bool Has(string attribute, string attributes) =>
        Regex.IsMatch(attributes, @"\s" + Regex.Escape(attribute) + @"(\s|=|$)", RegexOptions.IgnoreCase);

    private static int Span(string attributes) =>
        ColSpan().Match(attributes) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) && n > 0 ? n : 1;

    [GeneratedRegex(@"<thead\b[^>]*>(?<body>.*?)</thead>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Head();

    [GeneratedRegex(@"<tr\b[^>]*>(?<body>.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Row();

    [GeneratedRegex(@"<th\b(?<attrs>[^>]*)>(?<body>.*?)</th>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HeadCell();

    [GeneratedRegex(@"colspan\s*=\s*[""']?(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex ColSpan();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Markup();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>Writes the role of every row group, row and cell of one table's inner HTML (not of a table nested in it).</summary>
    internal static string AddRoles(string html)
    {
        var nested = 0;
        var inHead = false;
        return Tag()
            .Replace(
                html,
                m =>
                {
                    var closing = m.Groups["close"].Success;
                    var name = m.Groups["name"].Value.ToLowerInvariant();
                    if (name == "table")
                    {
                        nested += closing ? -1 : 1;
                        return m.Value;
                    }
                    if (nested > 0 || closing)
                    {
                        if (closing && nested == 0 && name == "thead")
                            inHead = false;
                        return m.Value;
                    }
                    if (name == "thead")
                        inHead = true;
                    else if (name is "tbody" or "tfoot")
                        inHead = false;
                    var role = name switch
                    {
                        "thead" or "tbody" or "tfoot" => "rowgroup",
                        "tr" => "row",
                        "th" => inHead ? "columnheader" : "rowheader",
                        _ => "cell",
                    };
                    var attributes = m.Groups["attrs"].Value;
                    if (RoleAttribute().IsMatch(attributes))
                        return m.Value;
                    return $"<{m.Groups["name"].Value} role=\"{role}\"{attributes}>";
                }
            );
    }

    [GeneratedRegex(@"<(?<close>/)?(?<name>table|thead|tbody|tfoot|tr|th|td)(?<attrs>(?:\s[^>]*)?)>", RegexOptions.IgnoreCase)]
    internal static partial Regex Tag();

    [GeneratedRegex(@"\srole\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex RoleAttribute();
}
