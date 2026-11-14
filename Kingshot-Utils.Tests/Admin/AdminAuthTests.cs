using System.Net;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Admin;

public class AdminAuthTests
{
    [Fact]
    public async Task Admin_index_redirects_anonymous_to_signin()
    {
        using var f = new SiteFactory();
        var res = await new AdminSession(f).GetAsync("/admin");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/signin", res.Headers.Location!.OriginalString.Split('?')[0]);
        Assert.Contains("returnUrl=%2Fadmin", res.Headers.Location.OriginalString);
    }

    [Fact]
    public async Task Login_page_renders_form_with_antiforgery_token()
    {
        using var f = new SiteFactory();
        var res = await new AdminSession(f).GetAsync("/admin/login");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("name=\"password\"", html);
        Assert.Contains("type=\"password\"", html);
        Assert.Contains("name=\"__RequestVerificationToken\"", html);
        Assert.Contains("autocomplete=\"current-password\"", html);
    }

    [Fact]
    public async Task Correct_initial_password_signs_in()
    {
        using var f = new SiteFactory();
        var session = new AdminSession(f);

        var login = await session.LoginAsync("owner-pass");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/admin", login.Headers.Location!.OriginalString);
        var setCookie = string.Join("\n", login.Headers.GetValues("Set-Cookie"));
        Assert.Contains(".KingshotUtils.Admin=", setCookie);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync("/admin")).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_rejected_without_signing_in()
    {
        using var f = new SiteFactory();
        var session = new AdminSession(f);

        var res = await session.LoginAsync("nope");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-login-error", await res.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await session.GetAsync("/admin")).StatusCode);
    }

    [Fact]
    public async Task Login_ignores_external_return_url()
    {
        using var f = new SiteFactory();
        var session = new AdminSession(f);

        var res = await session.PostFormAsync(
            "/admin/login",
            "/admin/login",
            new() { ["password"] = "owner-pass", ["returnUrl"] = "https://evil.example" }
        );

        Assert.Equal("/admin", res.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Login_post_without_antiforgery_token_is_rejected()
    {
        using var f = new SiteFactory();
        var session = new AdminSession(f);

        using var req = new HttpRequestMessage(HttpMethod.Post, "/admin/login")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["password"] = "owner-pass" }),
        };
        var res = await session.Client.SendAsync(req);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_five_times_locks_out_even_with_correct_password()
    {
        using var f = new SiteFactory();
        var session = new AdminSession(f);

        for (var i = 0; i < 5; i++)
        {
            await session.LoginAsync("wrong-" + i);
        }

        var res = await session.LoginAsync("owner-pass");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-login-locked", await res.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await session.GetAsync("/admin")).StatusCode);
    }

    [Fact]
    public async Task Logout_clears_the_session()
    {
        using var f = new SiteFactory();
        var session = await AdminSession.SignedInAsync(f);

        // Any page with a form supplies a token; the login form page works while signed in.
        var res = await session.PostFormAsync("/admin/login", "/admin/logout", new());

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await session.GetAsync("/admin")).StatusCode);
    }

    [Fact]
    public async Task Changed_password_replaces_initial_password()
    {
        using var f = new SiteFactory();
        using var scope = f.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<AdminCredentialService>();

        Assert.True(await svc.VerifyAsync("owner-pass"));
        Assert.True(await svc.ChangePasswordAsync("owner-pass", "a-much-longer-secret"));

        Assert.False(await svc.VerifyAsync("owner-pass"));
        Assert.True(await svc.VerifyAsync("a-much-longer-secret"));

        // And through the front door.
        var old = await new AdminSession(f).LoginAsync("owner-pass");
        Assert.Equal(HttpStatusCode.OK, old.StatusCode);
        var fresh = await new AdminSession(f).LoginAsync("a-much-longer-secret");
        Assert.Equal(HttpStatusCode.Redirect, fresh.StatusCode);
    }

    [Fact]
    public async Task Change_password_rejects_short_new_password()
    {
        using var f = new SiteFactory();
        using var scope = f.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<AdminCredentialService>();

        Assert.False(await svc.ChangePasswordAsync("owner-pass", "too-short"));
        Assert.True(await svc.VerifyAsync("owner-pass"));
    }

    [Fact]
    public async Task Change_password_rejects_wrong_current_password()
    {
        using var f = new SiteFactory();
        using var scope = f.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<AdminCredentialService>();

        Assert.False(await svc.ChangePasswordAsync("not-the-password", "a-much-longer-secret"));
        Assert.False(await svc.VerifyAsync("a-much-longer-secret"));
    }

    [Fact]
    public async Task Unconfigured_site_cannot_sign_in_and_explains_why()
    {
        using var f = new SiteFactory();
        var bare = f.WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration(
                (_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["Admin:InitialPassword"] = "" })
            )
        );
        var session = new AdminSession(bare);

        var html = await (await session.GetAsync("/admin/login")).Content.ReadAsStringAsync();
        Assert.Contains("Admin__InitialPassword", html);
        Assert.Contains("data-login-unconfigured", html);

        using var scope = bare.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<AdminCredentialService>();
        Assert.False(await svc.IsConfiguredAsync());
        Assert.False(await svc.VerifyAsync(""));
    }

    [Fact]
    public void Throttle_locks_for_five_minutes_after_five_failures_then_releases()
    {
        var clock = new FakeTimeProvider();
        var t = new LoginThrottle(clock);

        for (var i = 0; i < 4; i++)
        {
            t.RecordFailure("1.2.3.4");
        }

        Assert.False(t.IsLockedOut("1.2.3.4"));
        t.RecordFailure("1.2.3.4");
        Assert.True(t.IsLockedOut("1.2.3.4"));
        Assert.False(t.IsLockedOut("5.6.7.8"));

        clock.Advance(TimeSpan.FromMinutes(4.9));
        Assert.True(t.IsLockedOut("1.2.3.4"));
        clock.Advance(TimeSpan.FromMinutes(0.2));
        Assert.False(t.IsLockedOut("1.2.3.4"));

        // The count starts over once the lock lapses.
        t.RecordFailure("1.2.3.4");
        Assert.False(t.IsLockedOut("1.2.3.4"));
    }

    [Fact]
    public void Throttle_reset_clears_failures()
    {
        var t = new LoginThrottle(new FakeTimeProvider());
        for (var i = 0; i < 4; i++)
        {
            t.RecordFailure("ip");
        }

        t.Reset("ip");
        t.RecordFailure("ip");

        Assert.False(t.IsLockedOut("ip"));
    }
}
