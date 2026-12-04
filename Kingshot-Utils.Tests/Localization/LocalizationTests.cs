using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Localization;

public class LocalizationTests
{
    private static string ResourcesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources");
    }

    private static HashSet<string> ResxKeys(string file) =>
        XDocument
            .Load(Path.Combine(ResourcesDir(), file))
            .Root!.Elements("data")
            .Select(e => (string)e.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);

    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public void Every_english_resource_key_exists_in_arabic()
    {
        var en = ResxKeys("SharedResource.resx");
        var ar = ResxKeys("SharedResource.ar.resx");
        Assert.NotEmpty(en);
        Assert.Empty(en.Except(ar));
        Assert.Empty(ar.Except(en));
    }

    [Fact]
    public async Task Arabic_cookie_renders_rtl_layout_without_a_css_framework()
    {
        using var f = new SiteFactory();
        var client = Client(f);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/");
        req.Headers.Add("Cookie", ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar");
        var res = await client.SendAsync(req);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("lang=\"ar\"", html);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.DoesNotContain("bootstrap", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("الرئيسية", html); // Nav.Home from SharedResource.ar.resx
    }

    [Fact]
    public async Task Default_is_english_ltr()
    {
        using var f = new SiteFactory();
        var html = await Client(f).GetStringAsync("/");

        Assert.Contains("lang=\"en\"", html);
        Assert.Contains("dir=\"ltr\"", html);
        Assert.DoesNotContain("bootstrap", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Language_set_rejects_external_returnUrl()
    {
        using var f = new SiteFactory();
        var client = Client(f);

        // The switcher form carries an antiforgery token; fetch it the way a browser would.
        var page = await client.GetAsync("/");
        var html = await page.Content.ReadAsStringAsync();
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        var cookies = page.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]);

        using var post = new HttpRequestMessage(HttpMethod.Post, "/language/set")
        {
            Content = new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["culture"] = "ar",
                    ["returnUrl"] = "https://evil.example",
                    ["__RequestVerificationToken"] = token,
                }
            ),
        };
        post.Headers.Add("Cookie", string.Join("; ", cookies));
        var res = await client.SendAsync(post);

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/", res.Headers.Location!.OriginalString);
        var setCookie = string.Join("\n", res.Headers.GetValues("Set-Cookie"));
        Assert.Contains(".AspNetCore.Culture=c%3Dar%7Cuic%3Dar", setCookie);
    }

    [Fact]
    public async Task Banner_from_settings_is_shown()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync(new SiteSettings { Banner = "Maintenance at 22:00 UTC" });

        var html = await Client(f).GetStringAsync("/");

        Assert.Contains("Maintenance at 22:00 UTC", html);
    }

    [Fact]
    public async Task Utc_clock_present()
    {
        using var f = new SiteFactory();
        var html = await Client(f).GetStringAsync("/");

        Assert.Contains("id=\"utc-clock\"", html);
    }
}
