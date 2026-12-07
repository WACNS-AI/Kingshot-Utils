using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.ViewAs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static Kingshot_Utils.Tests.Accounts.PasswordKit;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>Email + password through the real pages: the sign-in form, the set-password link and the account page.</summary>
public class PasswordSignInTests
{
    internal static string Loc(HttpResponseMessage res) => res.Headers.Location!.OriginalString;

    internal static async Task<string> BodyAsync(HttpResponseMessage res) => await res.Content.ReadAsStringAsync();

    internal static Task<HttpResponseMessage> SignInAsync(UserSession s, string email, string password, string? returnUrl = null) =>
        s.PostFormAsync(
            "/signin",
            "/signin/password",
            new()
            {
                ["email"] = email,
                ["password"] = password,
                ["returnUrl"] = returnUrl ?? "/",
            }
        );

    internal static PasswordAccountService Svc(SiteFactory f) => f.Services.GetRequiredService<PasswordAccountService>();

    internal static (SiteFactory Factory, FakeTimeProvider Clock) NewClockFactory()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        return (NewFactory().ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock)), clock);
    }

    /// <summary>The text of the notice the page shows for a refused sign-in.</summary>
    internal static string? ErrorOf(string html)
    {
        var text = Regex
            .Match(html, "data-password-error=\"[a-z]+\">.*?<p class=\"k-notice__text\">(.*?)</p>", RegexOptions.Singleline)
            .Groups[1]
            .Value;
        return text.Length > 0 ? text : null;
    }

    // ------------------------------------------------------------- switches --
    [Fact]
    public async Task Email_sign_in_is_off_by_default_so_the_page_has_no_form_and_the_post_is_refused()
    {
        using var f = NewFactory();
        var s = new UserSession(f);
        var page = await BodyAsync(await s.GetAsync("/signin"));
        Assert.DoesNotContain("data-password-form", page);
        Assert.DoesNotContain("name=\"password\"", page);

        var res = await s.PostFormAsync("/signin", "/signin/password", new() { ["email"] = NewEmail(), ["password"] = NewPassword() });
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await s.PostFormAsync("/signin", "/signin/password/new", new() { ["email"] = NewEmail() })).StatusCode
        );
    }

    [Fact]
    public async Task When_on_the_sign_in_page_offers_the_form_but_not_sign_up_until_that_is_on_too()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var page = await BodyAsync(await new UserSession(f).GetAsync("/signin"));
        Assert.Contains("data-password-form", page);
        Assert.Contains("name=\"email\"", page);
        Assert.Contains("autocomplete=\"current-password\"", page);
        Assert.DoesNotContain("data-password-signup", page);
        Assert.DoesNotContain("data-no-providers", page); // the page is not "unavailable": email sign-in counts

        await SaveSettingsAsync(f, s => s with { PasswordSignupEnabled = true });
        var again = await BodyAsync(await new UserSession(f).GetAsync("/signin"));
        Assert.Contains("data-password-signup", again);
        Assert.Contains("/signin/password/new", again);
    }

    [Fact]
    public void Defaults_are_off_off_12_5_15_and_24_hours()
    {
        var s = new SiteSettings();
        Assert.False(s.PasswordSigninEnabled);
        Assert.False(s.PasswordSignupEnabled);
        Assert.Equal((12, 5, 15, 24), (s.PasswordMinLength, s.PasswordLockoutAttempts, s.PasswordLockoutMinutes, s.SetPasswordLinkHours));
    }

    // ----------------------------------------------- the owner's whole journey --
    [Fact]
    public async Task Owner_creates_an_account_opens_the_link_sets_a_password_signs_out_and_signs_in()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var owner = await AdminSession.SignedInAsync(f);
        var email = NewEmail();

        var created = await owner.PostFormAsync(
            "/admin/users",
            "/admin/users/create-account",
            new() { ["displayName"] = "Claude Test", ["email"] = email }
        );
        Assert.Equal(HttpStatusCode.OK, created.StatusCode); // the page itself, not a redirect: nothing in a URL
        Assert.Contains("no-store", created.Headers.CacheControl?.ToString());
        var html = await BodyAsync(created);
        var token = TokenIn(html)!;
        Assert.NotNull(token);
        Assert.Contains("data-password-link-page", html);
        Assert.Contains($"value=\"http://localhost/account/set-password/{token}\"", html);

        // The link is not shown again anywhere: not on the users page, not after a reload.
        var users = await BodyAsync(await owner.GetAsync("/admin/users"));
        Assert.Null(TokenIn(users));
        Assert.Contains("data-email-signin-state=\"pending\"", users);

        // Someone opens it in another browser and sets a password.
        var person = new UserSession(f);
        var open = await person.GetAsync($"/account/set-password/{token}");
        Assert.Equal(HttpStatusCode.OK, open.StatusCode);
        Assert.Contains("no-store", open.Headers.CacheControl?.ToString());
        Assert.Equal("no-referrer", open.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("noindex", open.Headers.GetValues("X-Robots-Tag").Single());
        var form = await BodyAsync(open);
        Assert.Contains(email, form);
        Assert.Contains("autocomplete=\"new-password\"", form);

        var password = NewPassword();
        var set = await person.PostFormAsync(
            $"/account/set-password/{token}",
            $"/account/set-password/{token}",
            new() { ["password"] = password, ["confirmPassword"] = password }
        );
        Assert.Equal(HttpStatusCode.Redirect, set.StatusCode);
        Assert.Equal("/account?r=passwordset", Loc(set));
        Assert.True(person.HasCookie(UserSession.UserCookie)); // signed in by the link
        var account = await BodyAsync(await person.GetAsync("/account"));
        Assert.Contains("Claude Test", account);
        Assert.Contains("data-account-password", account);

        // Sign out, then sign in with the email (any letter case) and the password.
        var signOut = await person.PostFormAsync("/account", "/signout");
        Assert.Equal(HttpStatusCode.Redirect, signOut.StatusCode);
        Assert.False(person.HasCookie(UserSession.UserCookie));
        var signIn = await SignInAsync(person, email.ToUpperInvariant(), password, "/account");
        Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);
        Assert.Equal("/account", Loc(signIn));
        Assert.True(person.HasCookie(UserSession.UserCookie));
        Assert.Contains("Claude Test", await BodyAsync(await person.GetAsync("/account")));

        // The link is spent.
        Assert.Equal(HttpStatusCode.NotFound, (await new UserSession(f).GetAsync($"/account/set-password/{token}")).StatusCode);
    }

    [Fact]
    public async Task The_link_signs_nobody_in_while_email_sign_in_is_off()
    {
        using var f = NewFactory();
        var email = NewEmail();
        var created = await Svc(f).CreateAccountAsync("Quiet", email, null);
        var person = new UserSession(f);
        var p = NewPassword();
        var url = $"/account/set-password/{created.Link!.Token}";
        var set = await person.PostFormAsync(url, url, new() { ["password"] = p, ["confirmPassword"] = p });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Contains("data-set-password-done", await BodyAsync(set));
        Assert.False(person.HasCookie(UserSession.UserCookie));
        Assert.Equal(PasswordSignInStatus.Success, (await Svc(f).SignInAsync(email, p)).Status); // the password was saved all the same
    }

    // ------------------------------------------------------ one message --
    [Fact]
    public async Task An_unknown_email_and_a_wrong_password_get_the_same_answer()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var (_, email, _) = await AccountWithPasswordAsync(Svc(f));
        var s = new UserSession(f);

        var wrong = await SignInAsync(s, email, NewPassword());
        var unknown = await SignInAsync(s, NewEmail(), NewPassword());
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Equal(wrong.StatusCode, unknown.StatusCode);
        var wrongHtml = await BodyAsync(wrong);
        var unknownHtml = await BodyAsync(unknown);
        Assert.NotNull(ErrorOf(wrongHtml));
        Assert.Equal(ErrorOf(wrongHtml), ErrorOf(unknownHtml));
        Assert.Contains("data-password-error=\"invalid\"", wrongHtml);
        Assert.False(s.HasCookie(UserSession.UserCookie));
        // The email the person typed is put back in the field; the password never is.
        Assert.Contains($"value=\"{email}\"", wrongHtml);
        Assert.DoesNotContain("name=\"password\" value", wrongHtml);
    }

    [Fact]
    public async Task A_locked_account_gives_the_same_answer_even_with_the_right_password()
    {
        using var f = NewFactory();
        await EnableAsync(f, s => s with { PasswordLockoutAttempts = 3 });
        var (id, email, password) = await AccountWithPasswordAsync(Svc(f));
        var s = new UserSession(f);

        string? wrongMessage = null;
        for (var i = 0; i < 3; i++)
            wrongMessage = ErrorOf(await BodyAsync(await SignInAsync(s, email, NewPassword())));
        Assert.True(await Svc(f).IsLockedAsync(id));

        var locked = await SignInAsync(s, email, password); // 4th request from this address: still under the address limit (5)
        Assert.Equal(HttpStatusCode.OK, locked.StatusCode);
        Assert.Equal(wrongMessage, ErrorOf(await BodyAsync(locked)));
        Assert.False(s.HasCookie(UserSession.UserCookie));
    }

    [Fact]
    public async Task One_address_is_stopped_after_five_failures_even_for_a_right_password()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var (_, email, password) = await AccountWithPasswordAsync(Svc(f));
        var s = new UserSession(f);
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await SignInAsync(s, NewEmail(), NewPassword())).StatusCode);

        var blocked = await SignInAsync(s, email, password);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Contains("data-password-error=\"ip\"", await BodyAsync(blocked));
        Assert.False(s.HasCookie(UserSession.UserCookie));
    }

    [Fact]
    public async Task The_address_limit_does_not_use_the_owner_login_counter()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var s = new UserSession(f);
        for (var i = 0; i < 6; i++)
            await SignInAsync(s, NewEmail(), NewPassword());
        var keys = await f.Services.GetRequiredService<IMySqlDb>().QueryAsync<string>("SELECT ip FROM login_failures");
        Assert.NotEmpty(keys);
        Assert.All(keys, k => Assert.StartsWith("pw-", k));
        Assert.All(keys, k => Assert.True(k.Length <= 45));
        Assert.Equal(HttpStatusCode.OK, (await new UserSession(f).GetAsync("/admin/login")).StatusCode); // the owner can still try
    }

    [Fact]
    public async Task A_banned_account_with_the_right_password_is_told_it_may_not_sign_in()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var (id, email, password) = await AccountWithPasswordAsync(Svc(f));
        await f.Services.GetRequiredService<AccountService>().SetBannedAsync(id, true);
        var s = new UserSession(f);
        var res = await SignInAsync(s, email, password);
        Assert.Contains("data-password-error=\"banned\"", await BodyAsync(res));
        Assert.False(s.HasCookie(UserSession.UserCookie));
    }

    [Fact]
    public async Task The_return_address_must_be_local()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var (_, email, password) = await AccountWithPasswordAsync(Svc(f));
        var s = new UserSession(f);
        Assert.Equal("/", Loc(await SignInAsync(s, email, password, "https://evil.example/x")));
    }

    [Fact]
    public async Task Forms_without_an_antiforgery_token_are_refused()
    {
        using var f = NewFactory();
        await EnableAsync(f, s => s with { PasswordSignupEnabled = true });
        var (id, email, password) = await AccountWithPasswordAsync(Svc(f));
        var s = new UserSession(f);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await s.PostAsync("/signin/password", new() { ["email"] = email, ["password"] = password })).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await s.PostAsync("/signin/password/new", new() { ["email"] = NewEmail(), ["password"] = NewPassword() })).StatusCode
        );
        var link = await Svc(f).IssueLinkAsync(id, null);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await s.PostAsync($"/account/set-password/{link!.Token}", new() { ["password"] = NewPassword() })).StatusCode
        );
        Assert.NotNull(await Svc(f).PeekLinkAsync(link.Token)); // not spent
    }

    // -------------------------------------------------------- bad links --
    [Fact]
    public async Task Unknown_expired_used_and_revoked_links_all_show_the_same_page()
    {
        var (f, clock) = NewClockFactory();
        using var _ = f;
        await EnableAsync(f);
        var svc = Svc(f);
        var a = await svc.CreateAccountAsync("A", NewEmail(), null);
        var expired = await svc.CreateAccountAsync("B", NewEmail(), null);
        var used = await svc.CreateAccountAsync("C", NewEmail(), null);
        var pw = NewPassword();
        await svc.SetPasswordWithLinkAsync(used.Link!.Token, pw, pw);
        var revoked = await svc.CreateAccountAsync("D", NewEmail(), null);
        await svc.RevokeLinksAsync(revoked.UserId!.Value);
        clock.Advance(TimeSpan.FromHours(25));
        var fresh = await svc.IssueLinkAsync(a.UserId!.Value, null); // issued after the advance, so still good

        var bodies = new List<string>();
        foreach (var token in new[] { new string('A', 43), expired.Link!.Token, used.Link.Token, revoked.Link!.Token, "not-a-token" })
        {
            var res = await new UserSession(f).GetAsync($"/account/set-password/{token}");
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
            Assert.Contains("no-store", res.Headers.CacheControl?.ToString());
            var body = await BodyAsync(res);
            body = Regex.Replace(body, "(__RequestVerificationToken\" type=\"hidden\" value=\")[^\"]+", "$1");
            bodies.Add(Regex.Replace(body, "/account/set-password/[^\"'\\s<]+", ""));
        }

        Assert.All(bodies, b => Assert.Contains("data-set-password-invalid", b));
        Assert.Single(bodies.Distinct());
        Assert.Equal(HttpStatusCode.OK, (await new UserSession(f).GetAsync($"/account/set-password/{fresh!.Token}")).StatusCode);
    }

    [Fact]
    public async Task A_bad_password_on_the_form_keeps_the_link_and_says_why()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var created = await Svc(f).CreateAccountAsync("Typo", NewEmail(), null);
        var url = $"/account/set-password/{created.Link!.Token}";
        var s = new UserSession(f);

        var tooShort = await BodyAsync(await s.PostFormAsync(url, url, new() { ["password"] = "short", ["confirmPassword"] = "short" }));
        Assert.Contains("data-set-password-error=\"weak.TooShort\"", tooShort);
        var good = NewPassword();
        var mismatch = await BodyAsync(await s.PostFormAsync(url, url, new() { ["password"] = good, ["confirmPassword"] = good + "x" }));
        Assert.Contains("data-set-password-error=\"mismatch\"", mismatch);
        var common = await BodyAsync(
            await s.PostFormAsync(url, url, new() { ["password"] = "iloveyou1234", ["confirmPassword"] = "iloveyou1234" })
        );
        Assert.Contains("data-set-password-error=\"weak.Common\"", common);
        Assert.False(s.HasCookie(UserSession.UserCookie));

        var ok = await s.PostFormAsync(url, url, new() { ["password"] = good, ["confirmPassword"] = good });
        Assert.Equal("/account?r=passwordset", Loc(ok));
    }

    [Fact]
    public async Task The_minimum_length_setting_is_the_rule_the_form_and_the_server_use()
    {
        using var f = NewFactory();
        await EnableAsync(f, s => s with { PasswordMinLength = 20 });
        var created = await Svc(f).CreateAccountAsync("Long", NewEmail(), null);
        var url = $"/account/set-password/{created.Link!.Token}";
        var s = new UserSession(f);
        Assert.Contains("minlength=\"20\"", await BodyAsync(await s.GetAsync(url)));
        var p = "Pw-" + Guid.NewGuid().ToString("N")[..10]; // 13 characters: fine at 12, short at 20
        Assert.Contains(
            "weak.TooShort",
            await BodyAsync(await s.PostFormAsync(url, url, new() { ["password"] = p, ["confirmPassword"] = p }))
        );
    }

    // ----------------------------------------------------------- sign up --
    [Fact]
    public async Task Sign_up_when_on_creates_a_signed_in_account_and_refuses_a_taken_email()
    {
        using var f = NewFactory();
        await EnableAsync(f, s => s with { PasswordSignupEnabled = true });
        var email = NewEmail();
        var password = NewPassword();
        var s = new UserSession(f);

        var res = await s.PostFormAsync(
            "/signin",
            "/signin/password/new",
            new()
            {
                ["displayName"] = "New Nora",
                ["email"] = email,
                ["password"] = password,
                ["confirmPassword"] = password,
                ["returnUrl"] = "/",
            }
        );
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.True(s.HasCookie(UserSession.UserCookie));
        Assert.Contains("New Nora", await BodyAsync(await s.GetAsync("/account")));

        var other = new UserSession(f);
        var taken = await BodyAsync(
            await other.PostFormAsync(
                "/signin",
                "/signin/password/new",
                new()
                {
                    ["email"] = email,
                    ["password"] = password,
                    ["confirmPassword"] = password,
                }
            )
        );
        Assert.Contains("data-password-signup-error=\"taken\"", taken);
        var mismatch = await BodyAsync(
            await other.PostFormAsync(
                "/signin",
                "/signin/password/new",
                new()
                {
                    ["email"] = NewEmail(),
                    ["password"] = password,
                    ["confirmPassword"] = "x" + password,
                }
            )
        );
        Assert.Contains("data-password-signup-error=\"mismatch\"", mismatch);
        Assert.False(other.HasCookie(UserSession.UserCookie));
    }

    [Fact]
    public async Task Sign_up_is_capped_per_address()
    {
        using var f = NewFactory();
        await EnableAsync(f, s => s with { PasswordSignupEnabled = true });
        HttpResponseMessage? last = null;
        for (var i = 0; i < 7; i++)
        {
            var p = NewPassword();
            last = await new UserSession(f).PostFormAsync(
                "/signin",
                "/signin/password/new",
                new()
                {
                    ["email"] = NewEmail(),
                    ["password"] = p,
                    ["confirmPassword"] = p,
                }
            );
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
    }

    // ------------------------------------------------------ account page --
    [Fact]
    public async Task Changing_the_password_keeps_this_browser_signed_in_and_ends_the_others()
    {
        var (f, clock) = NewClockFactory();
        using var _ = f;
        await EnableAsync(f);
        var (_, email, password) = await AccountWithPasswordAsync(Svc(f), "Pat");
        var here = new UserSession(f);
        var there = new UserSession(f);
        await SignInAsync(here, email, password);
        await SignInAsync(there, email, password);

        var page = await BodyAsync(await here.GetAsync("/account"));
        Assert.Contains("data-account-password", page);
        Assert.Contains($"<span dir=\"ltr\" data-account-password-email>{email}</span>", page);
        var change = RenderedForm.One(page, "/account/password/change");
        Assert.Equal(["confirmPassword", "currentPassword", "newPassword"], change.Offered);

        var next = NewPassword();
        var wrong = await change.SubmitAsync(
            here,
            RenderedForm.Changes(("currentPassword", NewPassword()), ("newPassword", next), ("confirmPassword", next))
        );
        Assert.Equal("/account?r=passwordwrong#acct-password", Loc(wrong));
        var mismatch = await change.SubmitAsync(
            here,
            RenderedForm.Changes(("currentPassword", password), ("newPassword", next), ("confirmPassword", next + "x"))
        );
        Assert.Equal("/account?r=passwordmismatch#acct-password", Loc(mismatch));
        var weak = await change.SubmitAsync(
            here,
            RenderedForm.Changes(("currentPassword", password), ("newPassword", "short"), ("confirmPassword", "short"))
        );
        Assert.Equal("/account?r=passwordweak#acct-password", Loc(weak));

        var done = await change.SubmitAsync(
            here,
            RenderedForm.Changes(("currentPassword", password), ("newPassword", next), ("confirmPassword", next))
        );
        Assert.Equal("/account?r=passwordchanged#acct-password", Loc(done));
        Assert.Contains("data-account-done=\"passwordchanged\"", await BodyAsync(await here.GetAsync("/account?r=passwordchanged")));

        // The stamp changed: at the next check the other browser is signed out; this one took the new stamp.
        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(HttpStatusCode.OK, (await here.GetAsync("/account")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await there.GetAsync("/account")).StatusCode);
        Assert.Equal(PasswordSignInStatus.Success, (await Svc(f).SignInAsync(email, next)).Status);
        Assert.Equal(PasswordSignInStatus.WrongPassword, (await Svc(f).SignInAsync(email, password)).Status);
    }

    [Fact]
    public async Task Remove_password_is_not_offered_when_it_is_the_only_way_in_and_is_refused_if_posted()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var (id, email, password) = await AccountWithPasswordAsync(Svc(f));
        var s = new UserSession(f);
        await SignInAsync(s, email, password);

        var page = await BodyAsync(await s.GetAsync("/account"));
        Assert.Empty(RenderedForm.With(page, "/account/password/remove"));
        Assert.Contains("data-password-last", page);
        var res = await s.PostFormAsync("/account", "/account/password/remove");
        Assert.Equal("/account?r=passwordlast#acct-password", Loc(res));
        Assert.NotNull(await Svc(f).GetStatusAsync(id));
    }

    [Fact]
    public async Task Remove_password_works_with_a_linked_provider_and_keeps_this_browser_signed_in()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var (id, email, password) = await AccountWithPasswordAsync(Svc(f));
        await f
            .Services.GetRequiredService<AccountService>()
            .LinkAsync(id, new ExternalIdentity("Google", "g-" + Guid.NewGuid().ToString("N"), "Pat", null, false, null));
        var s = new UserSession(f);
        await SignInAsync(s, email, password);

        var page = await BodyAsync(await s.GetAsync("/account"));
        var remove = RenderedForm.One(page, "/account/password/remove");
        Assert.True(remove.InsideConfirm);
        var res = await remove.SubmitAsync(s);
        Assert.Equal("/account?r=passwordremoved#acct-password", Loc(res));
        Assert.Null(await Svc(f).GetStatusAsync(id));
        Assert.Equal(HttpStatusCode.OK, (await s.GetAsync("/account")).StatusCode);
        Assert.DoesNotContain("data-account-password", await BodyAsync(await s.GetAsync("/account")));
    }

    [Fact]
    public async Task A_provider_can_be_unlinked_from_the_account_page_once_a_password_is_set()
    {
        using var f = NewFactory();
        await EnableAsync(f);
        var google = await GoogleUserAsync(f, "g-" + Guid.NewGuid().ToString("N"), "Gina");
        var added = await Svc(f).AddEmailSignInAsync(google, NewEmail(), null);
        var p = NewPassword();
        await Svc(f).SetPasswordWithLinkAsync(added.Link!.Token, p, p);
        var s = new UserSession(f);
        await SignInAsync(s, (await Svc(f).GetStatusAsync(google))!.Email, p);
        var page = await BodyAsync(await s.GetAsync("/account"));
        Assert.Contains("/account/unlink/Google", page);

        // Password sign-in switched off: the password can no longer be used, so it stops counting as a way in. The unlink button
        // goes and the unlink itself is refused, instead of leaving the user with no usable sign-in.
        await SaveSettingsAsync(f, x => x with { PasswordSigninEnabled = false });
        page = await BodyAsync(await s.GetAsync("/account"));
        Assert.DoesNotContain("/account/unlink/Google", page);
        Assert.False(await f.Services.GetRequiredService<AccountService>().UnlinkAsync(google, "Google", passwordCounts: false));
    }

    // ------------------------------------------------------------ view as --
    [Fact]
    public async Task View_as_refuses_the_password_pages_in_both_modes()
    {
        using var f = NewFactory();
        await SaveSettingsAsync(f, s => s with { ViewAsFullAccessEnabled = true, PasswordSigninEnabled = true });
        var (id, _, _) = await AccountWithPasswordAsync(Svc(f));
        var link = await Svc(f).IssueLinkAsync(id, null);
        var owner = await ViewAsHarness.OwnerAsync(f);
        foreach (var mode in new[] { "readonly", "full" })
        {
            await ViewAsHarness.StartOkAsync(owner, id, mode);
            foreach (var url in new[] { $"/account/set-password/{link!.Token}", "/account/password/change", "/signin/password" })
            {
                var res = await owner.GetAsync(url);
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
                Assert.Contains("data-viewas-blocked=\"forbidden\"", await BodyAsync(res));
            }

            foreach (
                var url in new[]
                {
                    "/account/password/change",
                    "/account/password/remove",
                    "/signin/password",
                    $"/account/set-password/{link!.Token}",
                }
            )
                Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync(url, new() { ["password"] = NewPassword() })).StatusCode);
            Assert.NotNull(await Svc(f).PeekLinkAsync(link!.Token)); // nothing spent
            Assert.Equal(HttpStatusCode.Redirect, (await owner.PostFormAsync("/", "/view-as/stop")).StatusCode); // end this view before the next mode
        }
    }
}
