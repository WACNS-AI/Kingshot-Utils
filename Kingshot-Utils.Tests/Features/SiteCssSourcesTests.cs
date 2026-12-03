namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// site.css is generated from the files in wwwroot/css/src (listed in _order.txt) by a build step and committed. A hand
/// edit of site.css, or an edit of a source without a build, would be lost or shipped half done, so the two must agree.
/// </summary>
public class SiteCssSourcesTests
{
    private static string CssDir => Path.Combine(SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css");

    private static string Normalise(string text) => text.Replace("\r\n", "\n");

    private static string[] SourceNames() =>
        File.ReadAllLines(Path.Combine(CssDir, "src", "_order.txt")).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();

    [Fact]
    public void Output_matches_its_sources()
    {
        var output = Normalise(File.ReadAllText(Path.Combine(CssDir, "site.css")));
        var header = output.IndexOf("\n\n", StringComparison.Ordinal);
        Assert.True(
            output.StartsWith("/* GENERATED FILE", StringComparison.Ordinal) && header > 0,
            "site.css lost its generated-file header; edit wwwroot/css/src, then build"
        );

        var expected = string.Concat(SourceNames().Select(n => Normalise(File.ReadAllText(Path.Combine(CssDir, "src", n)))));
        Assert.True(
            output[(header + 2)..] == expected,
            "site.css does not match wwwroot/css/src: edit wwwroot/css/src, then build (dotnet build runs the step) and commit site.css"
        );
    }

    [Fact]
    public void Every_source_file_is_in_the_order_list_and_exists_once()
    {
        var names = SourceNames();
        Assert.Equal(names.Length, names.Distinct().Count());
        var onDisk = Directory.GetFiles(Path.Combine(CssDir, "src"), "*.css").Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(onDisk, names.Order().ToArray());
    }
}
