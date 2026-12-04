using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The site ships no CSS framework: the views keep the class names they were written with (btn, form-control, row...),
/// and our own stylesheet defines every one of them. A view that uses a framework class nobody styles would look
/// unstyled, and a leftover framework reference would load a file that no longer exists.
/// </summary>
public class NoBootstrapTests
{
    private static string Root => Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils");

    private static IEnumerable<string> Views() =>
        Directory.EnumerateFiles(Path.Combine(Root, "Views"), "*.cshtml", SearchOption.AllDirectories);

    /// <summary>The class names the views use that used to come from the framework.</summary>
    public static TheoryData<string> FrameworkClasses() =>
        new()
        {
            "btn",
            "btn-primary",
            "btn-outline-primary",
            "btn-outline-danger",
            "btn-sm",
            "btn-link",
            "form-label",
            "form-control",
            "form-control-sm",
            "is-invalid",
            "form-select",
            "form-select-sm",
            "form-check",
            "form-check-input",
            "form-check-label",
            "form-check-inline",
            "form-text",
            "table",
            "table-responsive",
            "visually-hidden",
            "row",
            "g-3",
            "col-12",
            "col-sm-6",
            "col-lg-4",
            "badge",
            "alert",
            "list-unstyled",
            "d-block",
            "mt-2",
            "mt-3",
            "mb-0",
            "align-self-end",
        };

    [Theory]
    [MemberData(nameof(FrameworkClasses))]
    public void The_stylesheet_has_a_rule_for(string className) =>
        Assert.Matches(new Regex(@"\." + Regex.Escape(className) + @"(?![\w-])"), SiteCssTests.SiteCss);

    [Fact]
    public void Every_framework_style_class_in_a_view_has_a_rule()
    {
        // Any class that looks like the framework's naming (btn-*, form-*, col-*, dropdown-*, table-*, g-N, mt-N...) must
        // be styled, so a new view cannot lean on a class that no longer exists.
        var framework = new Regex(
            @"^(btn(-[a-z-]+)?|form-[a-z-]+|col(-[a-z0-9]+)+|dropdown(-[a-z-]+)?|table(-[a-z-]+)?|g[xy]?-\d|m[tbxy]?-\d|p[tbxy]?-\d|d-[a-z-]+|text-[a-z-]+|align-[a-z-]+|justify-[a-z-]+|flex-[a-z-]+|w-\d+|h-\d+|badge|alert(-[a-z-]+)?|row|container(-[a-z]+)?|card(-[a-z-]+)?|nav(-[a-z-]+)?|navbar(-[a-z-]+)?|list-[a-z-]+|visually-hidden)$"
        );
        var css = SiteCssTests.SiteCss;
        var unstyled = new SortedSet<string>(StringComparer.Ordinal);
        // The tag helpers write classes too: class="..." inside their markup strings and the value of a "class" attribute they set.
        var sources = Views().Concat(Directory.EnumerateFiles(Path.Combine(Root, "TagHelpers"), "*.cs"));
        foreach (var view in sources)
        {
            var text = File.ReadAllText(view).Replace("\\\"", "\"");
            var values = Regex
                .Matches(text, "class=\"([^\"]*)\"")
                .Select(m => m.Groups[1].Value)
                .Concat(
                    Regex
                        .Matches(text, @"SetAttribute\(""class"",([^;]*)\)")
                        .SelectMany(m => Regex.Matches(m.Groups[1].Value, "\"([^\"]*)\"").Select(x => x.Groups[1].Value))
                );
            foreach (var value in values)
            foreach (var token in Regex.Split(value, @"[^\w-]+").Where(t => t.Length > 0))
                if (framework.IsMatch(token) && !Regex.IsMatch(css, @"\." + Regex.Escape(token) + @"(?![\w-])"))
                    unstyled.Add($"{token} ({Path.GetFileName(view)})");
        }

        Assert.True(unstyled.Count == 0, "classes with no rule in site.css: " + string.Join(", ", unstyled));
    }

    [Fact]
    public void No_view_script_or_stylesheet_source_mentions_the_framework()
    {
        var files = Views()
            .Concat(Directory.EnumerateFiles(Path.Combine(Root, "wwwroot", "js"), "*.js", SearchOption.AllDirectories)) // core, features/ and shared/
            .Concat(Directory.EnumerateFiles(Path.Combine(Root, "wwwroot", "css", "src"), "*.css"));
        var offenders = files
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"bootstrap|data-bs-|--bs-|lib/", RegexOptions.IgnoreCase))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void The_framework_files_are_gone() =>
        Assert.False(Directory.Exists(Path.Combine(Root, "wwwroot", "lib")), "wwwroot/lib should not exist");
}
