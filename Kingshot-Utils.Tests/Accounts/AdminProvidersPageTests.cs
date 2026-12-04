using System.Net;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Accounts;

public class AdminProvidersPageTests
{
    private const string Secret = "super-secret-value-123";

    [Fact]
    public async Task Providers_page_requires_owner()
    {
        using var f = new SiteFactory();
        var client = f.CreateClient(new() { AllowAutoRedirect = false });
        var res = await client.GetAsync("/admin/providers");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("/signin", res.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Providers_page_shows_redirect_urls()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/providers")).Content.ReadAsStringAsync();
        Assert.Contains("http://localhost/signin-google", html);
        Assert.Contains("http://localhost/signin-discord", html);
        Assert.Contains("http://localhost/signin-facebook", html);
    }

    [Fact]
    public async Task Secret_never_rendered()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var res = await owner.PostFormAsync(
            "/admin/providers",
            "/admin/providers/Google/save",
            new() { ["clientId"] = "cid-123", ["secret"] = Secret }
        );
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);

        var html = await (await owner.GetAsync("/admin/providers?done=saved")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(Secret, html);
        Assert.Contains("cid-123", html);
        Assert.Contains("data-secret-state=\"set\"", html);
        Assert.Contains("data-admin-done=\"saved\"", html);
    }

    [Fact]
    public async Task Enable_without_credentials_shows_error()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var res = await owner.PostFormAsync("/admin/providers", "/admin/providers/Facebook/enabled", new() { ["enabled"] = "true" });
        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains("data-admin-error=\"NoCredentials\"", html);
        Assert.False(f.Services.GetRequiredService<AuthProviderStore>().IsEnabled("Facebook"));
    }

    [Fact]
    public async Task Unknown_provider_is_404()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var res = await owner.PostFormAsync("/admin/providers", "/admin/providers/Twitter/save", new() { ["clientId"] = "x" });
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Disable_shows_only_reachable_count_warning()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<AuthProviderStore>();
        await store.SaveAsync("Google", "cid", Secret);
        await store.SetEnabledAsync("Google", true);
        await f
            .Services.GetRequiredService<AccountService>()
            .SignInExternalAsync(new ExternalIdentity("Google", "g1", "Solo", null, false, null));

        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/providers")).Content.ReadAsStringAsync();
        Assert.Contains("data-only-reachable=\"1\"", html);
        Assert.DoesNotContain(Secret, html);
    }
}
