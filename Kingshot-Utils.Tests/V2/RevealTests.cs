using Kingshot_Utils.Features;

namespace Kingshot_Utils.Tests.V2;

/// <summary>The static side of the reveal module: it is a named page module, its draw rules ship in app.css and its script stays small.</summary>
public class RevealTests
{
    private static string Wwwroot => Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot");

    [Fact]
    public void The_module_is_named_and_maps_to_its_file()
    {
        Assert.Equal("k/reveal", PageModules.KReveal);
        Assert.Equal("~/js/k/reveal.js", PageModules.Path(PageModules.KReveal));
        Assert.True(File.Exists(Path.Combine(Wwwroot, "js", "k", "reveal.js")));
    }

    [Fact]
    public void Draw_rules_are_in_the_built_stylesheets_and_respect_reduced_motion()
    {
        foreach (var file in new[] { "app.css", "app.min.css" })
        {
            var css = File.ReadAllText(Path.Combine(Wwwroot, "css", file));
            Assert.Contains("data-reveal-state", css);
            Assert.Contains("stroke-dashoffset", css);
        }
        var source = File.ReadAllText(Path.Combine(Wwwroot, "css", "v2", "app", "54-reveal.css"));
        Assert.Contains("prefers-reduced-motion: reduce", source);
        Assert.Contains("@layer k-components", source);
        Assert.Contains("--k-reveal-ms: 600ms", source); // the one duration, read by the script too
        Assert.DoesNotContain("stroke-dashoffset 600ms", source);
    }

    [Fact]
    public void The_script_stays_small()
    {
        Assert.True(new FileInfo(Path.Combine(Wwwroot, "js", "k", "reveal.js")).Length < 12 * 1024);
    }
}
