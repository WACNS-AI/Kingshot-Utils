using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The scan behind "every class app.css styles has a user" (<c>V2.AppCssClassUsageTests</c> asserts it): the text of every view,
/// C# file and script under wwwroot/js that can write a class into a page, with comments removed, reduced to the places a class
/// can be written. A rule for a class nothing writes is dead weight every visitor downloads, so it is deleted rather than kept
/// "just in case". These tests keep the scan itself honest.
/// </summary>
public class SiteCssClassUsageTests
{
    /// <summary>The text of every file that can write a class into a page, with comments removed (a comment is not a user).</summary>
    internal static IReadOnlyList<(string Path, string Text)> UserFiles()
    {
        var app = RepoPaths.AppRoot();
        var files = Directory
            .EnumerateFiles(app, "*.*", SearchOption.AllDirectories)
            .Where(f => !IsBuildOutput(f, app))
            .Where(f =>
                f.EndsWith(".cshtml", StringComparison.Ordinal)
                || f.EndsWith(".cs", StringComparison.Ordinal)
                || (
                    f.EndsWith(".js", StringComparison.Ordinal)
                    && f.StartsWith(Path.Combine(app, "wwwroot", "js"), StringComparison.Ordinal)
                )
            );
        return files.Select(f => (f, WithoutComments(f, File.ReadAllText(f)))).ToList();
    }

    private static bool IsBuildOutput(string file, string app)
    {
        var relative = Path.GetRelativePath(app, file).Replace('\\', '/');
        return relative.StartsWith("bin/", StringComparison.Ordinal) || relative.StartsWith("obj/", StringComparison.Ordinal);
    }

    private static string WithoutComments(string path, string text)
    {
        if (path.EndsWith(".cshtml", StringComparison.Ordinal))
        {
            text = Regex.Replace(text, @"@\*.*?\*@", " ", RegexOptions.Singleline);
            text = Regex.Replace(text, "<!--.*?-->", " ", RegexOptions.Singleline);
        }
        text = Regex.Replace(text, @"/\*.*?\*/", " ", RegexOptions.Singleline);
        // A line comment starts at a line start or after a space or punctuation, so "https://" inside a string survives.
        return Regex.Replace(text, @"(?m)(^|[ \t;{}(),])//[^\n]*", "$1");
    }

    private static readonly Regex Tag = new(@"</?[A-Za-z][\w:.-]*", RegexOptions.Compiled);

    // Attributes whose values are ids, names, addresses or roles, never classes (an id often repeats a class name), and static
    // data-* values (the style guide's data-sg="panel" names a section, not a class).
    private static readonly Regex NotClassAttribute = new(
        @"(?<![\w-])(?:id|for|name|href|role|type|headers|list|form|popovertarget|aria-[\w-]+)\s*=\s*""[^""]*""|(?<![\w-])data-[\w-]+=""[^""@]*""",
        RegexOptions.Compiled
    );

    private static readonly Regex StringLiteral = new(
        @"""""""[\s\S]*?""""""|@""(?:[^""]|"""")*""|""(?:[^""\\\n]|\\.)*""|'(?:[^'\\\n]|\\.)*'|`(?:[^`\\]|\\.)*`",
        RegexOptions.Compiled
    );

    private static readonly Regex ClassList = new(@"^\s*-?[A-Za-z_][\w-]*(?:\s+-?[A-Za-z_][\w-]*)*\s*$", RegexOptions.Compiled);

    /// <summary>
    /// Where a class can be written. In a view: anywhere but a tag name, an id-like attribute or a static data-* value (Razor
    /// builds classes in code as often as in class="..."). In C# and script: a string that is a class list once its {holes} are
    /// left out ("kc-btn--sm", "chip chip--{kind}"), or a string of markup holding class=. So SQL, routes and messages that
    /// happen to contain a word like "table" are not users.
    /// </summary>
    internal static IReadOnlyList<string> Evidence() =>
        UserFiles()
            .Select(file =>
                file.Path.EndsWith(".cshtml", StringComparison.Ordinal)
                    ? NotClassAttribute.Replace(Tag.Replace(file.Text, " "), " ")
                    : string.Join(
                        "\n",
                        StringLiteral
                            .Matches(file.Text)
                            .Select(m => m.Value.Replace("\\\"", "\""))
                            .Where(s =>
                                s.Contains("class=", StringComparison.Ordinal)
                                || ClassList.IsMatch(Regex.Replace(s.Trim('"', '\'', '`', '@', '$'), @"\{[^{}]*\}", ""))
                            )
                    )
            )
            .ToList();

    private static bool IsUsed(string cls, IReadOnlyList<string> files)
    {
        var word = new Regex(@"(?<![\w-])" + Regex.Escape(cls) + @"(?![\w-])");
        return files.Any(f => word.IsMatch(f));
    }

    [Fact]
    public void The_scan_finds_the_shell_and_its_components_in_views_and_tag_helpers()
    {
        var evidence = Evidence();
        Assert.True(IsUsed("k-card", evidence), "k-card should be written by a view or tag helper");
        Assert.True(IsUsed("k-btn", evidence), "k-btn should be written by a tag helper");
    }

    [Fact]
    public void A_class_nothing_writes_is_not_found()
    {
        Assert.False(IsUsed("k-no-such-class-anywhere", Evidence()));
    }

    [Fact]
    public void The_scan_reads_source_files_and_skips_build_output()
    {
        var files = UserFiles();
        Assert.NotEmpty(files);
        Assert.DoesNotContain(files, f => f.Path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
    }
}
