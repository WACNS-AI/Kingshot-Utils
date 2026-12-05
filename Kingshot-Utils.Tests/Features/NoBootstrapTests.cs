using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The site ships no CSS framework: the views write k- classes that app.css defines. A view or tag helper that writes a
/// framework-style class (btn, form-control, col-*, mt-3...) would look unstyled, and a leftover framework reference would load
/// a file that no longer exists.
/// </summary>
public class NoBootstrapTests
{
    private static string Root => Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils");

    private static IEnumerable<string> Views() => Infrastructure.RepoPaths.ViewFiles();

    [Fact]
    public void No_view_or_tag_helper_writes_a_framework_style_class()
    {
        var framework = new Regex(
            @"^(btn(-[a-z-]+)?|form-[a-z-]+|col(-[a-z0-9]+)+|dropdown(-[a-z-]+)?|table(-[a-z-]+)?|g[xy]?-\d|m[tbxy]?-\d|p[tbxy]?-\d|d-[a-z-]+|text-[a-z-]+|align-[a-z-]+|justify-[a-z-]+|flex-[a-z-]+|w-\d+|h-\d+|badge|alert(-[a-z-]+)?|visually-hidden|row|container|card|nav|navbar|list-[a-z-]+)$"
        );
        var found = new SortedSet<string>(StringComparer.Ordinal);
        // The tag helpers write classes too: class="..." inside their markup strings and the value of a "class" attribute they set.
        var sources = Views()
            .Concat(Directory.EnumerateFiles(Path.Combine(Root, "TagHelpers"), "*.cs", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(Root, "wwwroot", "js"), "*.js", SearchOption.AllDirectories));
        foreach (var file in sources)
        {
            var text = File.ReadAllText(file).Replace("\\\"", "\"");
            var values = Regex
                .Matches(text, "class=\"([^\"]*)\"")
                .Select(m => m.Groups[1].Value)
                // Scripts name classes through className / classList: className = "a b", classList.add("a", "b").
                .Concat(Regex.Matches(text, @"className\s*=\s*""([^""]*)""").Select(m => m.Groups[1].Value))
                .Concat(Regex.Matches(text, @"classList\.(?:add|toggle|remove)\(([^)]*)\)").SelectMany(m => Regex.Matches(m.Groups[1].Value, "\"([^\"]*)\"").Select(x => x.Groups[1].Value)))
                .Concat(
                    Regex
                        .Matches(text, @"SetAttribute\(""class"",([^;]*)\)")
                        .SelectMany(m => Regex.Matches(m.Groups[1].Value, "\"([^\"]*)\"").Select(x => x.Groups[1].Value))
                );
            foreach (var value in values)
            foreach (var token in Regex.Split(value, @"[^\w-]+").Where(t => t.Length > 0 && !t.StartsWith('@')))
                if (framework.IsMatch(token))
                    found.Add($"{token} ({Path.GetFileName(file)})");
        }

        Assert.True(found.Count == 0, "framework-style classes: " + string.Join(", ", found));
    }

    [Fact]
    public void No_view_script_or_stylesheet_source_mentions_the_framework()
    {
        var files = Views()
            .Concat(Directory.EnumerateFiles(Path.Combine(Root, "wwwroot", "js"), "*.js", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(Root, "wwwroot", "css", "v2"), "*.css", SearchOption.AllDirectories));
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
