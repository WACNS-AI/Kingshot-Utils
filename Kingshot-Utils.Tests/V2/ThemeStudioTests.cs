using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>The theme studio: the form on /appearance, a form that posts to POST /theme.</summary>
public class ThemeStudioTests
{
    private static SiteFactory NewFactory() => new SiteFactory().ConfigureTestServices(s => s.AddShellProbes());

    private static async Task<string> PageAsync(SiteFactory f)
    {
        var owner = await AdminSession.SignedInAsync(f);
        var res = await owner.GetAsync("/appearance");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    private static string Studio(string html)
    {
        var start = html.IndexOf("<form class=\"k-studio\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "no theme studio");
        return html[start..html.IndexOf("</form>", start, StringComparison.Ordinal)];
    }

    private static List<string> Values(string studio) =>
        Regex.Matches(studio, "<input[^>]*type=\"radio\"[^>]*value=\"([a-z]+)\"").Select(m => m.Groups[1].Value).ToList();

    [Fact]
    public async Task Only_enabled_themes_listed()
    {
        using var f = NewFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { EnabledThemes = ["night", "jade"] });

        var studio = Studio(await PageAsync(f));

        Assert.Equal(["auto", "night", "jade"], Values(studio));
        // One preview tile per theme: a mini card inside its own data-theme (Auto shows a Night half and a Day half).
        Assert.Equal(3, Regex.Matches(studio, "class=\"k-studio-tile[ \"]").Count);
        Assert.Contains("class=\"k-studio-tile\" data-theme=\"night\"", studio);
        Assert.Contains("class=\"k-studio-tile\" data-theme=\"jade\"", studio);
        Assert.Contains("class=\"k-studio-half\" data-theme=\"day\"", studio);
    }

    [Fact]
    public async Task Auto_is_first()
    {
        using var f = NewFactory();

        var values = Values(Studio(await PageAsync(f)));

        Assert.Equal("auto", values[0]);
        Assert.Equal(["auto", "night", "day", "ember", "jade", "contrast"], values);
    }

    [Fact]
    public async Task Works_without_js()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/appearance")).Content.ReadAsStringAsync();
        var studio = Studio(html);

        // A plain form: posts to /theme, carries the token and the page to come back to, and has its own submit button.
        Assert.Matches("<form[^>]*method=\"post\"[^>]*action=\"/theme\"", studio);
        Assert.Contains("aria-live=\"polite\"", studio);
        Assert.Contains("name=\"__RequestVerificationToken\"", studio);
        Assert.Matches("name=\"returnUrl\" value=\"~/appearance\"", studio);
        Assert.Matches("<button[^>]*type=\"submit\"", studio);
        // The current theme is already ticked, so the form is right without a script.
        Assert.Single(Regex.Matches(studio, "<input[^>]*type=\"radio\"[^>]*checked"));

        var res = await owner.PostFormAsync("/appearance", "/theme", new() { ["theme"] = "day", ["returnUrl"] = "/appearance" });

        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Equal("/appearance", res.Headers.Location?.OriginalString);
        Assert.Contains("k_theme=day", string.Join("\n", res.Headers.GetValues("Set-Cookie")));
    }

    [Fact]
    public async Task The_footer_and_the_me_menu_link_to_the_page()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/__test/k/app-shell")).Content.ReadAsStringAsync();

        Assert.Matches("<a href=\"/appearance\" data-footer-appearance>Appearance and language</a>", html);
        Assert.Contains("data-nav=\"me.appearance\"", html);
        Assert.DoesNotContain("studio-sheet", html);
        Assert.DoesNotContain("k-studio-open", html);
    }
}
