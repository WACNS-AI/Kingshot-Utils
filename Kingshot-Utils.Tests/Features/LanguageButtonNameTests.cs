using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Features;

/// <summary>WCAG 2.5.3: the language button's accessible name carries its visible short name ("EN", "ع"). No database needed.</summary>
public class LanguageButtonNameTests
{
    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils", "Views", "Shared", "_Layout.cshtml")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    [Theory]
    [InlineData("SharedResource.resx")]
    [InlineData("SharedResource.ar.resx")]
    public void The_name_resource_takes_the_own_name_and_the_short_name(string file)
    {
        var xml = File.ReadAllText(Path.Combine(Repo(), "Kingshot-Utils", "Resources", file));
        var value = Regex.Match(xml, "<data name=\"Shell.LanguageButton\"[^>]*><value>([^<]*)</value>").Groups[1].Value;
        Assert.Contains("{0}", value, StringComparison.Ordinal);
        Assert.Contains("{1}", value, StringComparison.Ordinal);
    }

    [Fact]
    public void Both_header_language_controls_use_it()
    {
        var cshtml = File.ReadAllText(Path.Combine(Repo(), "Kingshot-Utils", "Views", "Shared", "_Layout.cshtml"));
        Assert.Equal(2, Regex.Count(cshtml, Regex.Escape("L[\"Shell.LanguageButton\", LanguageLabels.Own(currentLang), LanguageLabels.Short(currentLang)]")));
        Assert.DoesNotContain("aria-label=\"@L[\"Shell.Language\"]: @LanguageLabels.Own", cshtml, StringComparison.Ordinal);
    }
}
