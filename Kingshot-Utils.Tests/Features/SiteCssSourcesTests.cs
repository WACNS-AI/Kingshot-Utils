namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// site.css (readable) and site.min.css (served) are generated from the files in wwwroot/css/src (listed in _order.txt)
/// by a build step and committed. A hand edit of either, or an edit of a source without a build, would be lost or shipped
/// half done, so all three must agree. The checks use Build/SiteCss.cs, the same code the build step runs.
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
        Assert.True(
            output.StartsWith("/* GENERATED FILE", StringComparison.Ordinal),
            "site.css lost its generated-file header; edit wwwroot/css/src, then build"
        );
        Assert.True(
            output == global::SiteCss.Concat(Path.Combine(CssDir, "src")),
            "site.css does not match wwwroot/css/src: edit wwwroot/css/src, then build (dotnet build runs the step) and commit site.css"
        );
    }

    [Fact]
    public void The_served_file_is_the_minified_output()
    {
        var output = Normalise(File.ReadAllText(Path.Combine(CssDir, "site.css")));
        var served = Normalise(File.ReadAllText(Path.Combine(CssDir, "site.min.css")));
        Assert.True(
            served == global::SiteCss.Minify(output),
            "site.min.css does not match site.css: edit wwwroot/css/src, then build (dotnet build runs the step) and commit both files"
        );
        Assert.DoesNotContain("/*", served);
    }

    [Theory]
    [InlineData("/* note */\na {\n  color: red;\n}\n", "a{color:red}")]
    [InlineData(".a, .b > .c {  margin: 0 auto ; }", ".a,.b > .c{margin:0 auto}")]
    // A space before ':' is a descendant combinator and must stay.
    [InlineData(".shell :focus-visible { outline: 0 }", ".shell :focus-visible{outline:0}")]
    // Spaces round + and - are required inside calc().
    [InlineData("a { width: calc(100% - 2 * 1rem + 4px) }", "a{width:calc(100% - 2 * 1rem + 4px)}")]
    // Text in strings is copied as is, comment markers and escaped quotes included.
    [InlineData("a::before { content: \"/* x */  ;  {\\\"}\" }", "a::before{content:\"/* x */  ;  {\\\"}\"}")]
    [InlineData("a { grid-template-areas: 'a  b'\n    'c d'; }", "a{grid-template-areas:'a  b' 'c d'}")]
    [InlineData("@media (min-width: 40rem) and (hover: hover) {\n  a { b: c }\n}", "@media (min-width:40rem) and (hover:hover){a{b:c}}")]
    [InlineData("@layer x {\n  a/* gap */b { c: d !important; }\n}", "@layer x{a b{c:d !important}}")]
    public void Minify_drops_only_what_css_does_not_need(string css, string expected) =>
        Assert.Equal(expected, global::SiteCss.Minify(css));

    [Theory]
    [InlineData("a { b: c } /* never closed")]
    [InlineData("a::before { content: \"never closed }")]
    public void Minify_refuses_broken_input(string css) => Assert.Throws<FormatException>(() => global::SiteCss.Minify(css));

    [Fact]
    public void Every_source_file_is_in_the_order_list_and_exists_once()
    {
        var names = SourceNames();
        Assert.Equal(names.Length, names.Distinct().Count());
        var onDisk = Directory.GetFiles(Path.Combine(CssDir, "src"), "*.css").Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(onDisk, names.Order().ToArray());
    }
}
