using System.Net;
using System.Security.Claims;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Theming;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.V2;

public class ThemeTests
{
    private sealed class FakeSettings(SiteSettings settings) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(settings);

        public Task SaveAsync(SiteSettings s, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakePreferences(ThemeId? saved) : IUserPreferenceStore
    {
        public Task<ThemeId?> GetThemeAsync(long userId, CancellationToken ct) => Task.FromResult(saved);

        public Task SetThemeAsync(long userId, ThemeId theme, CancellationToken ct) => Task.CompletedTask;
    }

    private static Task<ThemeId> Resolve(SiteSettings site, string? cookie = null, ThemeId? saved = null, bool signedIn = false)
    {
        var resolver = new ThemeResolver(new SafeSiteSettings(new FakeSettings(site), NullLogger<SafeSiteSettings>.Instance), new FakePreferences(saved));
        var ctx = new DefaultHttpContext();
        if (cookie is not null)
            ctx.Request.Headers.Cookie = $"k_theme={cookie}";
        if (signedIn)
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "7"), new Claim(ClaimTypes.Name, "x")], "test"));
        return resolver.ResolveAsync(ctx, CancellationToken.None);
    }

    [Fact]
    public async Task No_cookie_uses_site_default() =>
        Assert.Equal(ThemeId.Jade, await Resolve(new SiteSettings { DefaultTheme = "jade" }));

    [Fact]
    public async Task Cookie_theme_wins_when_enabled() =>
        Assert.Equal(ThemeId.Ember, await Resolve(new SiteSettings { DefaultTheme = "jade" }, cookie: "ember"));

    [Theory]
    [InlineData("ember")]
    [InlineData("<script>")]
    [InlineData("Night")]
    [InlineData("")]
    public async Task Disabled_or_unknown_cookie_falls_back(string cookie)
    {
        var site = new SiteSettings { DefaultTheme = "jade", EnabledThemes = ["night", "day", "jade", "contrast"] };

        Assert.Equal(ThemeId.Jade, await Resolve(site, cookie: cookie));
    }

    [Fact]
    public async Task Auto_cookie_is_always_allowed() =>
        Assert.Equal(ThemeId.Auto, await Resolve(new SiteSettings { DefaultTheme = "jade", EnabledThemes = ["jade"] }, cookie: "auto"));

    [Fact]
    public async Task Signed_in_account_beats_cookie() =>
        Assert.Equal(ThemeId.Day, await Resolve(new SiteSettings(), cookie: "ember", saved: ThemeId.Day, signedIn: true));

    [Fact]
    public async Task Signed_in_account_with_a_disabled_theme_falls_back_to_cookie() =>
        Assert.Equal(
            ThemeId.Jade,
            await Resolve(new SiteSettings { EnabledThemes = ["night", "jade"] }, cookie: "jade", saved: ThemeId.Ember, signedIn: true)
        );

    [Fact]
    public async Task Saved_theme_is_ignored_for_a_visitor_who_is_not_signed_in() =>
        Assert.Equal(ThemeId.Auto, await Resolve(new SiteSettings(), saved: ThemeId.Ember));

    private static async Task<(SeededSite Site, UserSession User)> UserAsync()
    {
        var site = await SeededSite.CreateAsync();
        return (site, await site.UserAsync());
    }

    private static string SetCookie(HttpResponseMessage res) =>
        string.Join("\n", res.Headers.TryGetValues("Set-Cookie", out var v) ? v : []);

    [Fact]
    public async Task Post_theme_sets_cookie_and_saves_for_user()
    {
        var (site, user) = await UserAsync();
        await using var _ = site;

        var res = await user.PostFormAsync("/", "/theme", new() { ["theme"] = "ember", ["returnUrl"] = "/kingdoms" });

        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Equal("/kingdoms", res.Headers.Location?.OriginalString);
        var cookie = SetCookie(res);
        Assert.Contains("k_theme=ember", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=", cookie, StringComparison.OrdinalIgnoreCase);
        var saved = await site.Factory.Services.GetRequiredService<IUserPreferenceStore>().GetThemeAsync(user.UserId!.Value, CancellationToken.None);
        Assert.Equal(ThemeId.Ember, saved);
    }

    [Fact]
    public async Task Post_theme_for_a_guest_sets_the_cookie_only()
    {
        await using var site = await SeededSite.CreateAsync();
        var guest = new UserSession(site.Factory);

        var res = await guest.PostFormAsync("/", "/theme", new() { ["theme"] = "jade" });

        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Equal("/", res.Headers.Location?.OriginalString);
        Assert.Contains("k_theme=jade", SetCookie(res));
    }

    [Theory]
    [InlineData("https://evil.example/x")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("javascript:alert(1)")]
    public async Task Post_theme_rejects_foreign_return_url(string returnUrl)
    {
        var (site, user) = await UserAsync();
        await using var _ = site;

        var res = await user.PostFormAsync("/", "/theme", new() { ["theme"] = "night", ["returnUrl"] = returnUrl });

        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Equal("/", res.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Post_theme_expands_an_application_relative_return_url()
    {
        var (site, user) = await UserAsync();
        await using var _ = site;

        var res = await user.PostFormAsync("/", "/theme", new() { ["theme"] = "night", ["returnUrl"] = "~/kingdoms" });

        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Equal("/kingdoms", res.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Post_theme_requires_antiforgery()
    {
        var (site, user) = await UserAsync();
        await using var _ = site;

        var res = await user.PostAsync("/theme", new() { ["theme"] = "night" });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.DoesNotContain("k_theme", SetCookie(res));
    }

    [Theory]
    [InlineData("ember")]
    [InlineData("neon")]
    [InlineData("")]
    public async Task Post_theme_refuses_disabled_theme(string theme)
    {
        var (site, user) = await UserAsync();
        await using var _ = site;
        var settings = site.Factory.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { EnabledThemes = ["night", "day"] });

        var res = await user.PostFormAsync("/", "/theme", new() { ["theme"] = theme });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.DoesNotContain("k_theme", SetCookie(res));
        Assert.Null(await site.Factory.Services.GetRequiredService<IUserPreferenceStore>().GetThemeAsync(user.UserId!.Value, CancellationToken.None));
    }

    [Fact]
    public async Task Signing_in_puts_the_saved_theme_on_the_browser()
    {
        await using var site = await SeededSite.CreateAsync();
        await SignInFlowTests.EnableAsync(site.Factory, "Google");
        var store = site.Factory.Services.GetRequiredService<IUserPreferenceStore>();
        await store.SetThemeAsync(site.UserId, ThemeId.Jade, CancellationToken.None);
        var visitor = new UserSession(site.Factory);
        await visitor.ExternalAsync(SeededSite.UserIdentity);

        var res = await visitor.GetAsync("/signin/callback");

        Assert.Contains("k_theme=jade", SetCookie(res));
    }

    [Fact]
    public async Task Deleting_the_account_removes_the_preference()
    {
        await using var site = await SeededSite.CreateAsync();
        var store = site.Factory.Services.GetRequiredService<IUserPreferenceStore>();
        await store.SetThemeAsync(site.UserId, ThemeId.Day, CancellationToken.None);

        // Through the account service, as the account page's delete does, so the real delete flow is what removes the row.
        await site.Factory.Services.GetRequiredService<Kingshot_Utils.Features.Accounts.AccountService>().DeleteAsync(site.UserId);

        Assert.Null(await store.GetThemeAsync(site.UserId, CancellationToken.None));
    }
}
