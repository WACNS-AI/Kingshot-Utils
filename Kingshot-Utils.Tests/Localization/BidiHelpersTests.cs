using System.Text.RegularExpressions;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Tests.Features;
using Microsoft.AspNetCore.Html;

namespace Kingshot_Utils.Tests.Localization;

/// <summary>R1 and R6 of the Arabic rule set: names and tags are isolates, and no view prints one bare.</summary>
public class BidiHelpersTests
{
    private static string Render(IHtmlContent content)
    {
        using var writer = new StringWriter();
        content.WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);
        return writer.ToString();
    }

    [Fact]
    public void An_alliance_tag_is_a_left_to_right_isolate_with_its_brackets_inside()
    {
        Assert.Equal("""<bdi dir="ltr">[NAM]</bdi>""", Render(BidiHtmlExtensions.Tag("NAM")));
        Assert.Equal("""<bdi class="k-kchip-tag" dir="ltr">[NAM]</bdi>""", Render(BidiHtmlExtensions.Tag(" NAM ", "k-kchip-tag")));
        Assert.Equal("", Render(BidiHtmlExtensions.Tag(null)));
        Assert.Equal("", Render(BidiHtmlExtensions.Tag("  ")));
    }

    [Fact]
    public void A_tag_with_markup_characters_is_encoded()
    {
        Assert.Equal("""<bdi dir="ltr">[&lt;b&gt;]</bdi>""", Render(BidiHtmlExtensions.Tag("<b>")));
    }

    /// <summary>
    /// Razor output of a nickname or alliance tag property outside the helpers (<c>Html.PlayerName</c>, <c>Html.AllianceTag</c>, <c>Html.GameName</c>), and
    /// a bracketed tag printed as <c>[@tag]</c>. Inside an attribute value or a string (an odd number of quotes before the match) it is not markup, so it passes.
    /// </summary>
    private static readonly Regex RawName = new(@"@\(?\s*(?!Html\.)[A-Za-z_][\w.?]*\.(NickName|Nickname|AllianceTag)\b", RegexOptions.Compiled);

    private static readonly Regex RawBracketTag = new(@"\[@[\w.]+\]", RegexOptions.Compiled);

    [Fact]
    public void No_view_prints_a_nickname_or_an_alliance_tag_outside_the_helpers()
    {
        var root = Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils");
        var allow = File.ReadAllLines(Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils.Tests", "Localization", "BidiAllow.txt"))
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split('|'))
            .Select(p => (File: p[0].Trim(), Text: p[1].Trim()))
            .ToList();
        var used = new HashSet<(string, string)>();
        var bad = new List<string>();

        foreach (var path in Directory.EnumerateFiles(root, "*.cshtml", SearchOption.AllDirectories).Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            var rel = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                foreach (var m in RawName.Matches(line).Concat(RawBracketTag.Matches(line)))
                {
                    if (line[..m.Index].Count(c => c == '"') % 2 == 1)
                        continue;
                    var hit = allow.FirstOrDefault(a => a.File == rel && line.Contains(a.Text, StringComparison.Ordinal));
                    if (hit.File is not null)
                    {
                        used.Add(hit);
                        continue;
                    }

                    bad.Add($"{rel}:{i + 1}: {line.Trim()}");
                }
            }
        }

        Assert.True(
            bad.Count == 0,
            "Print names with Html.PlayerName and tags with Html.AllianceTag, or list the line in Localization/BidiAllow.txt with a reason:" + Environment.NewLine + string.Join(Environment.NewLine, bad)
        );
        Assert.True(used.Count == allow.Count, "BidiAllow.txt lists a line that no longer exists: " + string.Join("; ", allow.Except(used)));
    }
}
