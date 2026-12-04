using System.Net;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Accounts;

public class SignInFlowTests
{
    internal static ExternalIdentity Id(
        string provider,
        string key,
        string? email = null,
        bool verified = false,
        string? name = "Player One",
        string? avatar = null
    ) => new(provider, key, name, email, verified, avatar);

    internal static async Task EnableAsync(SiteFactory f, params string[] providers)
    {
        var store = f.Services.GetRequiredService<AuthProviderStore>();
        foreach (var p in providers)
        {
            await store.SaveAsync(p, $"cid-{p}", "test-secret");
            Assert.True(await store.SetEnabledAsync(p, true));
        }
    }

    /// <summary>Where a redirect points, as a path and query (the cookie handler's own redirects are absolute URLs).</summary>
    internal static string Loc(HttpResponseMessage res) =>
        res.Headers.Location!.IsAbsoluteUri ? res.Headers.Location.PathAndQuery : res.Headers.Location.OriginalString;

    internal static Task<long> UserCountAsync(SiteFactory f) =>
        f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<long>("SELECT COUNT(*) FROM users")!;

    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    [Fact]
    public async Task Test_endpoints_exist_only_when_the_test_filter_is_registered()
    {
        using var f = new SiteFactory();
        var s = new UserSession(f);
        Assert.False((await s.PostAsync("/__test/signin", new() { ["provider"] = "Google", ["key"] = "x" })).IsSuccessStatusCode);
        Assert.False((await s.PostAsync("/__test/external", new() { ["provider"] = "Google", ["key"] = "x" })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Signin_page_lists_only_enabled_providers()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var html = await (await new UserSession(f).GetAsync("/signin")).Content.ReadAsStringAsync();
        Assert.Contains("data-provider=\"Google\"", html);
        Assert.DoesNotContain("data-provider=\"Discord\"", html);
        Assert.DoesNotContain("data-provider=\"Facebook\"", html);
    }

    [Fact]
    public async Task Signin_page_without_enabled_providers_says_so()
    {
        using var f = NewFactory();
        var res = await new UserSession(f).GetAsync("/signin");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-no-providers", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Signin_page_keeps_only_local_return_urls()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var s = new UserSession(f);
        var local = await (await s.GetAsync("/signin?returnUrl=%2Fplayers%3Fq%3D1")).Content.ReadAsStringAsync();
        Assert.Contains("name=\"returnUrl\" value=\"/players?q=1\"", local);
        var foreign = await (await s.GetAsync("/signin?returnUrl=https%3A%2F%2Fevil.example%2F")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("value=\"https://evil.example", foreign);
        Assert.Contains("name=\"returnUrl\" value=\"/\"", foreign);
    }

    [Fact]
    public async Task Signin_page_shows_friendly_message_for_known_error_codes_only()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var s = new UserSession(f);
        Assert.Contains("data-signin-error=\"denied\"", await (await s.GetAsync("/signin?error=denied")).Content.ReadAsStringAsync());
        Assert.DoesNotContain("data-signin-error", await (await s.GetAsync("/signin?error=%3Cscript%3E")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Challenge_for_disabled_provider_returns_404()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var res = await new UserSession(f).PostFormAsync("/signin", "/signin/Discord");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Challenge_for_unknown_provider_returns_404()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var res = await new UserSession(f).PostFormAsync("/signin", "/signin/Twitter");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Challenge_requires_antiforgery_token()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var res = await new UserSession(f).PostAsync("/signin/Google", []);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Challenge_for_enabled_provider_redirects_to_it_with_our_callback()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var res = await new UserSession(f).PostFormAsync("/signin", "/signin/Google", new() { ["returnUrl"] = "/players" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var location = res.Headers.Location!.ToString();
        Assert.StartsWith("https://accounts.google.com/", location);
        Assert.Contains("redirect_uri=http%3A%2F%2Flocalhost%2Fsignin-google", location);
    }

    [Fact]
    public async Task Callback_path_for_disabled_provider_returns_404()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var s = new UserSession(f);
        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/signin-discord?code=x&state=y")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/signin-facebook")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync("/SignIn-Facebook")).StatusCode);
    }

    [Fact]
    public async Task Remote_failure_redirects_to_signin_with_a_message_instead_of_a_500()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var res = await new UserSession(f).GetAsync("/signin-google?code=x&state=not-a-real-state");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/signin?error=failed", Loc(res));
    }

    [Fact]
    public async Task Callback_creates_user_and_signs_in()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var s = new UserSession(f);
        await s.ExternalAsync(Id("Google", "g1", "a@example.com", true), returnUrl: "/players");

        var res = await s.GetAsync("/signin/callback");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/players", Loc(res));
        Assert.True(s.HasCookie(UserSession.UserCookie));
        Assert.False(s.HasCookie(UserSession.ExternalCookie)); // the temporary cookie is spent
        Assert.Equal(1, await UserCountAsync(f));
        Assert.Contains("Player One", await (await s.GetAsync("/account")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Callback_without_external_cookie_redirects_to_signin()
    {
        using var f = NewFactory();
        var s = new UserSession(f);
        var res = await s.GetAsync("/signin/callback");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/signin?error=failed", Loc(res));
        Assert.False(s.HasCookie(UserSession.UserCookie));
    }

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/")]
    [InlineData("/\\evil.example")]
    [InlineData("javascript:alert(1)")]
    public async Task Callback_rejects_non_local_return_url(string returnUrl)
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var s = new UserSession(f);
        await s.ExternalAsync(Id("Google", "g1"), returnUrl: returnUrl);

        var res = await s.GetAsync("/signin/callback");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/", Loc(res));
    }

    [Fact]
    public async Task Callback_with_taken_email_shows_link_instructions()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord");
        await f.Services.GetRequiredService<AccountService>().SignInExternalAsync(Id("Google", "g1", "a@example.com", true));
        var s = new UserSession(f);
        await s.ExternalAsync(Id("Discord", "d1", "a@example.com", true));

        var res = await s.GetAsync("/signin/callback");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains("data-email-in-use", html);
        Assert.Contains("Google", html);
        Assert.False(s.HasCookie(UserSession.UserCookie));
        Assert.Equal(1, await UserCountAsync(f)); // no user row added
    }

    [Fact]
    public async Task Banned_user_callback_is_refused()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var accounts = f.Services.GetRequiredService<AccountService>();
        var created = Assert.IsType<SignInOutcome.Created>(await accounts.SignInExternalAsync(Id("Google", "g1")));
        await accounts.SetBannedAsync(created.User.Id, true);
        var s = new UserSession(f);
        await s.ExternalAsync(Id("Google", "g1"));

        var res = await s.GetAsync("/signin/callback");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/signin?error=banned", Loc(res));
        Assert.False(s.HasCookie(UserSession.UserCookie));
    }

    [Fact]
    public async Task Callback_for_provider_disabled_mid_flight_is_refused()
    {
        using var f = NewFactory();
        var s = new UserSession(f);
        await s.ExternalAsync(Id("Discord", "d1")); // Discord was never enabled
        var res = await s.GetAsync("/signin/callback");
        Assert.Equal("/signin?error=failed", Loc(res));
        Assert.False(s.HasCookie(UserSession.UserCookie));
        Assert.Equal(0, await UserCountAsync(f));
    }

    [Fact]
    public async Task Signout_clears_cookie()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        Assert.True(s.HasCookie(UserSession.UserCookie));

        var res = await s.PostFormAsync("/account", "/signout");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.False(s.HasCookie(UserSession.UserCookie));
        Assert.Equal(HttpStatusCode.Redirect, (await s.GetAsync("/account")).StatusCode);
    }

    [Fact]
    public async Task Signout_requires_antiforgery_token()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        Assert.Equal(HttpStatusCode.BadRequest, (await s.PostAsync("/signout", [])).StatusCode);
        Assert.True(s.HasCookie(UserSession.UserCookie));
    }

    [Fact]
    public async Task Signed_in_visitor_visiting_signin_is_sent_on()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var res = await s.GetAsync("/signin?returnUrl=%2Fplayers");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/players", Loc(res));
    }

    [Fact]
    public async Task Banned_user_cookie_is_rejected_after_validation_interval()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var f = NewFactory().ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock));
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        await f.Services.GetRequiredService<AccountService>().SetBannedAsync(s.UserId!.Value, true);

        // Inside the 5-minute window the cookie is trusted without a database check.
        clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(HttpStatusCode.OK, (await s.GetAsync("/account")).StatusCode);

        clock.Advance(TimeSpan.FromMinutes(2));
        var res = await s.GetAsync("/account");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/signin", Loc(res));
        Assert.False(s.HasCookie(UserSession.UserCookie));
    }

    [Fact]
    public async Task Valid_cookie_survives_revalidation_and_refreshes_last_seen()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
        using var f = NewFactory().ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock));
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));

        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(HttpStatusCode.OK, (await s.GetAsync("/account")).StatusCode);

        var user = await f.Services.GetRequiredService<AccountService>().GetAsync(s.UserId!.Value);
        Assert.Equal(new DateTime(2026, 11, 1, 12, 6, 0, DateTimeKind.Utc), user!.LastSeenUtc!.Value, TimeSpan.FromSeconds(1));
        // Revalidated just now, so a request one minute later does not check again.
        clock.Advance(TimeSpan.FromMinutes(1));
        await f.Services.GetRequiredService<AccountService>().SetBannedAsync(s.UserId.Value, true);
        Assert.Equal(HttpStatusCode.OK, (await s.GetAsync("/account")).StatusCode);
    }

    [Fact]
    public async Task Changed_security_stamp_signs_the_cookie_out()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var f = NewFactory().ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock));
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var accounts = f.Services.GetRequiredService<AccountService>();
        await accounts.SetBannedAsync(s.UserId!.Value, true);
        await accounts.SetBannedAsync(s.UserId.Value, false); // unbanned, but the stamp has changed

        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(HttpStatusCode.Redirect, (await s.GetAsync("/account")).StatusCode);
    }
}
