using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Kingshot_Utils.TagHelpers;

/// <summary>
/// Explicit table roles for <c>table.kc-table</c> and everything inside it: <c>table</c>, <c>rowgroup</c> on thead, tbody and
/// tfoot, <c>row</c>, <c>columnheader</c> (a head cell), <c>rowheader</c> (a row's own th) and <c>cell</c>. Below 640px the
/// rows are drawn as cards with <c>display: block</c>, and Safari's VoiceOver then forgets they were a table unless the roles
/// say so; on a desktop the roles repeat what the elements already mean. A page writes plain table markup and gets them.
/// The roles are written into the rendered rows (so the cells themselves stay plain HTML, not tag helpers); a role the markup
/// already gives is kept, and a table nested inside is left alone.
/// </summary>
[HtmlTargetElement("table", Attributes = "class")]
public sealed partial class KcTableTagHelper : TagHelper
{
    // Runs after the other table helpers, so it sees the finished rows.
    public override int Order => 1000;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var classes = output.Attributes.TryGetAttribute("class", out var css) ? css.Value?.ToString() ?? "" : "";
        if (!classes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("kc-table"))
            return;

        if (!output.Attributes.ContainsName("role"))
            output.Attributes.SetAttribute("role", "table");
        var content = output.Content.IsModified ? output.Content.GetContent() : (await output.GetChildContentAsync()).GetContent();
        output.Content.SetHtmlContent(AddRoles(content));
    }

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
