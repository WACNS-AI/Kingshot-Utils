namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// app.css and admin.css (readable) and their .min.css twins (served) are generated from the files in wwwroot/css/v2/app and
/// v2/admin by a build step and committed (<c>V2.AppCssTests</c> checks that each output equals its sources). These checks keep
/// the sources well formed, and keep the minifier of Build/SiteCss.cs, the code that build step runs, correct.
/// </summary>
public class SiteCssSourcesTests
{
    private static string V2 => Path.Combine(SiteCssTests.CssDir, "v2");

    [Theory]
    [InlineData("app")]
    [InlineData("admin")]
    public void Every_source_file_is_numbered_and_unique(string bundle)
    {
        var names = Directory.GetFiles(Path.Combine(V2, bundle), "*").Select(f => Path.GetFileName(f)).ToList();
        Assert.NotEmpty(names);
        Assert.All(names, n => Assert.Matches(@"^\d\d-[a-z0-9-]+\.css$", n));
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void Only_the_app_and_admin_bundles_have_sources()
    {
        var folders = Directory.GetDirectories(V2).Select(d => Path.GetFileName(d)).Order().ToArray();
        Assert.Equal(["admin", "app"], folders);
    }

    [Theory]
    [InlineData("app.min.css")]
    [InlineData("admin.min.css")]
    public void The_served_file_has_no_comments(string file)
    {
        var served = File.ReadAllText(Path.Combine(SiteCssTests.CssDir, file));
        Assert.DoesNotContain("/*", served);
        Assert.StartsWith("@layer", served);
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
}
