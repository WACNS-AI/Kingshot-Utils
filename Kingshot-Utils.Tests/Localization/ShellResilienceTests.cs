using System.Net;
using Kingshot_Utils.Models;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kingshot_Utils.Tests.Localization;

public class ShellResilienceTests
{
    private sealed class ThrowingSettings : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => throw new InvalidOperationException("settings store down");

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) =>
            throw new InvalidOperationException("settings store down");
    }

    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Theory]
    // "/" reads its home kingdom from settings, so an unreadable store ends it in the branded error page (500); the shell
    // around it still renders with defaults. The error page itself is a plain 200.
    [InlineData("/", 500)]
    [InlineData("/Home/Error", 200)]
    public async Task Pages_render_with_defaults_when_settings_cannot_be_read(string path, int status)
    {
        // Production: the branded error page. (Development shows the developer exception page, which has no shell.)
        using var f = new SiteFactory()
            .WithEnvironment("Production")
            .ConfigureTestServices(s =>
            {
                s.RemoveAll<ISiteSettingsService>();
                s.AddSingleton<ISiteSettingsService, ThrowingSettings>();
            });

        var res = await Client(f).GetAsync(path);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal((HttpStatusCode)status, res.StatusCode);
        Assert.Contains("Kingdom Command", html);
        Assert.Contains("value=\"en\"", html);
        Assert.Contains("value=\"ar\"", html);
    }

    [Fact]
    public async Task Invalid_culture_code_is_skipped_in_the_language_select()
    {
        using var f = new SiteFactory();
        await f
            .Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(new SiteSettings { EnabledCultures = ["en", "not a culture!", "ar"] });

        var res = await Client(f).GetAsync("/");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("value=\"en\"", html);
        Assert.Contains("value=\"ar\"", html);
        Assert.DoesNotContain("not a culture!", html);
    }

    [Fact]
    public async Task Chronicle_links_only_safe_hrefs()
    {
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddControllersWithViews().AddApplicationPart(typeof(ChronicleProbeController).Assembly)
        );

        var html = await Client(f).GetStringAsync("/test/chronicle");

        Assert.Contains("class=\"k-chronicle\"", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.Contains("href=\"/kvk\"", html);
        Assert.Contains("href=\"https://example.com/x\"", html);
        Assert.Contains("Script chip", html); // still shown, just not as a link
    }

    [Fact]
    public async Task Chronicle_heading_follows_the_page_h1_and_is_drawn_once()
    {
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddControllersWithViews().AddApplicationPart(typeof(ChronicleProbeController).Assembly)
        );

        var html = await Client(f).GetStringAsync("/test/chronicle");

        // Reading order: the page's h1 (in the page header), then the chronicle's h2, all inside main.
        var h1 = html.IndexOf("<h1", StringComparison.Ordinal);
        var chronicle = html.IndexOf("id=\"chronicle-title\"", StringComparison.Ordinal);
        Assert.True(h1 >= 0 && chronicle > h1, $"chronicle heading at {chronicle}, page h1 at {h1}");
        Assert.True(chronicle < html.IndexOf("</main>", StringComparison.Ordinal), "the chronicle should sit in main, under the page header");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "class=\"k-chronicle\""));
    }

    [Fact]
    public async Task Chronicle_is_hidden_when_empty()
    {
        using var f = new SiteFactory();
        var html = await Client(f).GetStringAsync("/");

        Assert.DoesNotContain("class=\"k-chronicle\"", html);
    }
}

[Route("test/chronicle")]
public sealed class ChronicleProbeController : Controller
{
    [HttpGet]
    public IActionResult Get()
    {
        ViewData[ChronicleItem.ViewDataKey] = new List<ChronicleItem>
        {
            new("Script chip", ChronicleKind.Loss, "javascript:alert(1)"),
            new("Local chip", ChronicleKind.Win, "/kvk"),
            new("External chip", ChronicleKind.Info, "https://example.com/x"),
        };
        return View(RepoPaths.ViewVirtualPath("Home/Index.cshtml"), new Kingshot_Utils.Features.Home.MyCommandVm(
                Kingshot_Utils.Features.Home.HomeMode.Welcome,
                Kingshot_Utils.Features.Me.MeContext.Anonymous,
                new Kingshot_Utils.Features.Access.FeatureGate.NeedsSignIn(),
                Kingshot_Utils.Features.Home.Section<Kingshot_Utils.Features.Home.MyPlayerVm>.Hidden,
                Kingshot_Utils.Features.Home.Section<Kingshot_Utils.Features.GiftCodes.GiftCardVm>.Hidden,
                Kingshot_Utils.Features.Home.Section<Kingshot_Utils.Features.Home.KingdomBriefingVm>.Hidden,
                null,
                false,
                false,
                false,
                Kingshot_Utils.Features.Home.HomeVm.NotConfigured with
                {
                    Welcome = new Kingshot_Utils.Features.Home.WelcomeVm([], 0, DateTime.UtcNow.AddHours(5), null, null),
                }
            )
        );
    }
}
