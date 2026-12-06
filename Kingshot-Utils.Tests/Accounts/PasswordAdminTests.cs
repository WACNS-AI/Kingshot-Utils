using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.ViewAs;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.PasswordKit;
using static Kingshot_Utils.Tests.Accounts.PasswordSignInTests;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>The owner's side of email sign-in (Create account, the links, the settings), its audit trail and log hygiene, and Arabic.</summary>
public class PasswordAdminTests
{
    // -------------------------------------------------------- owner only --
    [Fact]
    public async Task Only_the_owner_can_create_accounts_or_change_the_settings()
    {
        using var f = NewFactory();
        await ViewAsHarness.OwnerAsync(f);
        var plain = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plain", name: "Plain Pat"));
        var anon = new UserSession(f);
        foreach (var who in new[] { plain, anon })
        {
            foreach (
                var url in new[]
                {
                    "/admin/users/create-account",
                    "/admin/users/password-settings",
                    $"/admin/users/{plain.UserId}/email-signin",
                    $"/admin/users/{plain.UserId}/password-link",
                    $"/admin/users/{plain.UserId}/password/remove",
                    $"/admin/users/{plain.UserId}/password-link/revoke",
                }
            )
            {
                var res = await who.PostFormAsync(who == plain ? "/account" : "/signin", url, new() { ["displayName"] = "X", ["email"] = NewEmail() });
                Assert.True(res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect, $"{url} answered {(int)res.StatusCode}");
            }
        }

        Assert.Equal(0, await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_passwords"));
        Assert.False((await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).PasswordSigninEnabled);
    }

    [Fact]
    public async Task An_owner_account_without_the_admin_cookie_can_create_one_too_and_it_is_recorded_under_that_owner()
    {
        using var f = NewFactory();
        var owner = await ViewAsHarness.OwnerAsync(f);
        var res = await owner.PostFormAsync(
            "/admin/users",
            "/admin/users/create-account",
            new() { ["displayName"] = "By Owner", ["email"] = NewEmail() }
        );
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var createdBy = await f
            .Services.GetRequiredService<IMySqlDb>()
            .ExecuteScalarAsync<long?>("SELECT created_by_user_id FROM password_links LIMIT 1");
        Assert.Equal(owner.UserId, createdBy);
    }

    // ----------------------------------------------------- admin forms --
    [Fact]
    public async Task The_admin_forms_keep_their_fields_and_save_what_is_posted()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await BodyAsync(await owner.GetAsync("/admin/users"));

        var settings = RenderedForm.One(html, "/admin/users/password-settings");
        Assert.Equal(
            [
                "PasswordLockoutAttempts",
                "PasswordLockoutMinutes",
                "PasswordMinLength",
                "PasswordSigninEnabled",
                "PasswordSignupEnabled",
                "SetPasswordLinkHours",
                "__RequestVerificationToken",
            ],
            settings.Names
        );
        Assert.Equal("12", settings.ValueOf("PasswordMinLength"));
        Assert.Equal("5", settings.ValueOf("PasswordLockoutAttempts"));
        Assert.Equal("15", settings.ValueOf("PasswordLockoutMinutes"));
        Assert.Equal("24", settings.ValueOf("SetPasswordLinkHours"));
        Assert.Null(settings.ValueOf("PasswordSigninEnabled"));
        Assert.Null(settings.ValueOf("PasswordSignupEnabled"));

        var saved = await settings.SubmitAsync(
            owner,
            "/admin/users",
            new Dictionary<string, string?>
            {
                ["PasswordSigninEnabled"] = "true",
                ["PasswordMinLength"] = "14",
                ["PasswordLockoutAttempts"] = "4",
                ["PasswordLockoutMinutes"] = "30",
                ["SetPasswordLinkHours"] = "48",
            }
        );
        Assert.Equal("/admin/users?done=pw-settings", Loc(saved));
        var s = await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
        Assert.True(s.PasswordSigninEnabled);
        Assert.False(s.PasswordSignupEnabled);
        Assert.Equal((14, 4, 30, 48), (s.PasswordMinLength, s.PasswordLockoutAttempts, s.PasswordLockoutMinutes, s.SetPasswordLinkHours));
        Assert.Contains("Email sign-in settings saved.", await BodyAsync(await owner.GetAsync("/admin/users?done=pw-settings")));

        var create = RenderedForm.One(html, "/admin/users/create-account");
        Assert.Equal(["__RequestVerificationToken", "displayName", "email"], create.Names);
        Assert.True(create.HasAntiforgeryToken);
    }

    [Theory]
    [InlineData("7", "5", "15", "24")]
    [InlineData("65", "5", "15", "24")]
    [InlineData("12", "2", "15", "24")]
    [InlineData("12", "21", "15", "24")]
    [InlineData("12", "5", "0", "24")]
    [InlineData("12", "5", "1441", "24")]
    [InlineData("12", "5", "15", "0")]
    [InlineData("12", "5", "15", "169")]
    [InlineData("", "5", "15", "24")]
    public async Task Settings_outside_their_range_are_refused_and_nothing_is_saved(
        string min,
        string attempts,
        string minutes,
        string hours
    )
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await BodyAsync(await owner.GetAsync("/admin/users"));
        var res = await RenderedForm
            .One(html, "/admin/users/password-settings")
            .SubmitAsync(
                owner,
                "/admin/users",
                new Dictionary<string, string?>
                {
                    ["PasswordMinLength"] = min,
                    ["PasswordLockoutAttempts"] = attempts,
                    ["PasswordLockoutMinutes"] = minutes,
                    ["SetPasswordLinkHours"] = hours,
                    ["PasswordSigninEnabled"] = "true",
                }
            );
        Assert.Equal("/admin/users?error=pw-range", Loc(res));
        Assert.False((await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).PasswordSigninEnabled);
    }

    [Fact]
    public async Task Create_account_refuses_a_bad_name_a_bad_email_and_a_taken_one()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var email = NewEmail();
        Assert.Equal(
            "/admin/users?error=pw-email",
            Loc(
                await owner.PostFormAsync(
                    "/admin/users",
                    "/admin/users/create-account",
                    new() { ["displayName"] = "A", ["email"] = "nope" }
                )
            )
        );
        Assert.Equal(
            "/admin/users?error=pw-name",
            Loc(
                await owner.PostFormAsync("/admin/users", "/admin/users/create-account", new() { ["displayName"] = " ", ["email"] = email })
            )
        );
        Assert.Equal(
            HttpStatusCode.OK,
            (
                await owner.PostFormAsync("/admin/users", "/admin/users/create-account", new() { ["displayName"] = "A", ["email"] = email })
            ).StatusCode
        );
        Assert.Equal(
            "/admin/users?error=pw-taken",
            Loc(
                await owner.PostFormAsync(
                    "/admin/users",
                    "/admin/users/create-account",
                    new() { ["displayName"] = "B", ["email"] = email.ToUpperInvariant() }
                )
            )
        );
        Assert.Contains("Another account already uses that email", await BodyAsync(await owner.GetAsync("/admin/users?error=pw-taken")));
    }

    [Fact]
    public async Task The_owner_can_add_an_email_sign_in_issue_a_new_link_revoke_it_and_remove_the_password()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var google = await GoogleUserAsync(f, "g-" + Guid.NewGuid().ToString("N"), "Gina Google");
        var email = NewEmail();

        var add = RenderedForm.One(await BodyAsync(await owner.GetAsync("/admin/users")), $"/admin/users/{google}/email-signin");
        Assert.Equal(["__RequestVerificationToken", "email", "page", "q"], add.Names);
        var added = await owner.PostFormAsync("/admin/users", $"/admin/users/{google}/email-signin", new() { ["email"] = email });
        var first = TokenIn(await BodyAsync(added))!;
        Assert.NotNull(first);

        var second = TokenIn(await BodyAsync(await owner.PostFormAsync("/admin/users", $"/admin/users/{google}/password-link", new())))!;
        Assert.NotEqual(first, second);
        Assert.Null(await Svc(f).PeekLinkAsync(first));
        Assert.NotNull(await Svc(f).PeekLinkAsync(second));

        var revoke = await owner.PostFormAsync("/admin/users", $"/admin/users/{google}/password-link/revoke", new());
        Assert.Equal("/admin/users?done=pw-revoked", Loc(revoke));
        Assert.Null(await Svc(f).PeekLinkAsync(second));

        var third = TokenIn(await BodyAsync(await owner.PostFormAsync("/admin/users", $"/admin/users/{google}/password-link", new())))!;
        var p = NewPassword();
        await Svc(f).SetPasswordWithLinkAsync(third, p, p);
        Assert.Contains("data-email-signin-state=\"on\"", await BodyAsync(await owner.GetAsync("/admin/users")));

        var removed = await owner.PostFormAsync("/admin/users", $"/admin/users/{google}/password/remove", new());
        Assert.Equal("/admin/users?done=pw-removed", Loc(removed));
        Assert.Null(await Svc(f).GetStatusAsync(google));
        Assert.Equal(
            "/admin/users?error=pw-none",
            Loc(await owner.PostFormAsync("/admin/users", $"/admin/users/{google}/password/remove", new()))
        );
        Assert.Equal(
            "/admin/users?error=pw-none",
            Loc(await owner.PostFormAsync("/admin/users", $"/admin/users/{google}/password-link", new()))
        );
    }

    [Fact]
    public async Task The_owner_cannot_strip_the_only_way_into_an_account()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var (id, _, _) = await AccountWithPasswordAsync(Svc(f));
        var res = await owner.PostFormAsync("/admin/users", $"/admin/users/{id}/password/remove", new());
        Assert.Equal("/admin/users?error=pw-last", Loc(res));
        Assert.NotNull(await Svc(f).GetStatusAsync(id));
    }

    [Fact]
    public async Task The_users_list_finds_an_account_by_its_email_sign_in_address_and_shows_its_state()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var (_, email, _) = await AccountWithPasswordAsync(Svc(f), "Findable Fay");
        var html = await BodyAsync(await owner.GetAsync("/admin/users?q=" + Uri.EscapeDataString(email)));
        Assert.Contains("Findable Fay", html);
        Assert.Contains("data-email-signin-state=\"on\"", html);
    }

    // --------------------------------------------------- logs and audit --
    [Fact]
    public async Task No_audit_row_holds_an_email_a_password_or_a_token()
    {
        using var f = NewFactory();
        await EnableAsync(f, s => s with { PasswordSignupEnabled = true });
        var owner = await AdminSession.SignedInAsync(f);
        var email = NewEmail();
        var created = await owner.PostFormAsync(
            "/admin/users",
            "/admin/users/create-account",
            new() { ["displayName"] = "Audit Ann", ["email"] = email }
        );
        var token = TokenIn(await BodyAsync(created))!;

        var person = new UserSession(f);
        var password = NewPassword();
        var wrong = NewPassword();
        await person.PostFormAsync(
            $"/account/set-password/{token}",
            $"/account/set-password/{token}",
            new() { ["password"] = password, ["confirmPassword"] = password }
        );
        await person.PostFormAsync("/account", "/signout");
        await SignInAsync(person, email, wrong);
        await SignInAsync(person, NewEmail(), wrong);
        await SignInAsync(person, email, password);
        var next = NewPassword();
        await RenderedForm
            .One(await BodyAsync(await person.GetAsync("/account")), "/account/password/change")
            .SubmitAsync(person, RenderedForm.Changes(("currentPassword", password), ("newPassword", next), ("confirmPassword", next)));
        var signupEmail = NewEmail();
        var signupPassword = NewPassword();
        await new UserSession(f).PostFormAsync(
            "/signin",
            "/signin/password/new",
            new()
            {
                ["email"] = signupEmail,
                ["password"] = signupPassword,
                ["confirmPassword"] = signupPassword,
            }
        );

        var db = f.Services.GetRequiredService<IMySqlDb>();
        var rows = await db.QueryAsync<string>(
            "SELECT CONCAT_WS('|', action, COALESCE(actor_name, ''), COALESCE(target, ''), COALESCE(details, ''), COALESCE(outcome, '')) FROM audit_log"
        );
        Assert.NotEmpty(rows);
        foreach (var secret in new[] { email, signupEmail, password, wrong, next, signupPassword, token })
            Assert.All(rows, r => Assert.DoesNotContain(secret, r, StringComparison.OrdinalIgnoreCase));

        var actions = rows.Select(r => r.Split('|')[0]).ToList();
        Assert.Contains("admin.users.create-account", actions);
        Assert.Contains("auth.password-set", actions);
        Assert.Contains("auth.password-signin", actions);
        Assert.Contains("auth.password-signup", actions);
        Assert.Contains("account.password-change", actions);
        var signIns = rows.Where(r => r.StartsWith("auth.password-signin|", StringComparison.Ordinal))
            .Select(r => r.Split('|')[^1])
            .ToList();
        Assert.Contains("wrong-password", signIns);
        Assert.Contains("unknown", signIns);
        Assert.Contains("ok", signIns);
        Assert.Contains(
            rows,
            r => r.StartsWith("auth.password-set|", StringComparison.Ordinal) && r.Contains("token=***", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task The_request_log_never_holds_the_link_token()
    {
        using var f = NewFactory();
        var created = await Svc(f).CreateAccountAsync("Logged", NewEmail(), null);
        var token = created.Link!.Token;
        await new UserSession(f).GetAsync($"/account/set-password/{token}");
        var guest = new UserSession(f);
        await guest.GetAsync($"/account/set-password/{token}");

        // The request log is written in the background: wait for it, then read it back.
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var paths = new List<string>();
        for (var i = 0; i < 40 && paths.Count == 0; i++)
        {
            await Task.Delay(150);
            paths = (await db.QueryAsync<string>("SELECT path FROM request_log WHERE path LIKE '/account/set-password/%'")).ToList();
        }

        Assert.All(paths, p => Assert.Equal("/account/set-password/***", p));
        var everything = string.Join(
            '\n',
            await db.QueryAsync<string>("SELECT CONCAT_WS(' ', path, COALESCE(query, ''), COALESCE(referer, '')) FROM request_log")
        );
        Assert.DoesNotContain(token, everything);
    }

    // ------------------------------------------------------------ Arabic --
    [Fact]
    public async Task The_pages_render_in_arabic_and_right_to_left_with_the_email_left_to_right()
    {
        using var f = NewFactory();
        await EnableAsync(f, s => s with { PasswordSignupEnabled = true });
        var (id, email, password) = await AccountWithPasswordAsync(Svc(f), "سارة");
        var link = await Svc(f).IssueLinkAsync(id, null);

        var s = new UserSession(f);
        s.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");

        var signIn = await BodyAsync(await s.GetAsync("/signin"));
        Assert.Contains("dir=\"rtl\"", signIn);
        Assert.Contains("البريد الإلكتروني", signIn);
        Assert.Contains("كلمة المرور", signIn);
        Assert.Contains("تسجيل الدخول بالبريد", signIn);
        Assert.Contains("إنشاء حساب ببريدك الإلكتروني", signIn);
        Assert.Contains("dir=\"ltr\"", signIn);

        var set = await BodyAsync(await s.GetAsync($"/account/set-password/{link!.Token}"));
        Assert.Contains("تعيين كلمة المرور", set);
        Assert.Contains($"<strong dir=\"ltr\" data-set-password-email>{email}</strong>", set);

        var wrong = await BodyAsync(await SignInAsync(s, email, NewPassword()));
        Assert.Contains("البريد الإلكتروني أو كلمة المرور غير صحيحة", wrong);

        await SignInAsync(s, email, password);
        var account = await BodyAsync(await s.GetAsync("/account"));
        Assert.Contains("تسجيل الدخول بالبريد", account);
        Assert.Contains("تغيير كلمة المرور", account);
        Assert.Contains($"<span dir=\"ltr\" data-account-password-email>{email}</span>", account);

        var invalid = await BodyAsync(await s.GetAsync("/account/set-password/" + new string('A', 43)));
        Assert.Contains("هذا الرابط لا يعمل", invalid);
    }

    [Fact]
    public async Task The_admin_pages_render_in_arabic()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        owner.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");
        var users = await BodyAsync(await owner.GetAsync("/admin/users"));
        Assert.Contains("إنشاء حساب", users);
        Assert.Contains("تسجيل الدخول بالبريد", users);
        var created = await BodyAsync(
            await owner.PostFormAsync(
                "/admin/users",
                "/admin/users/create-account",
                new() { ["displayName"] = "سارة", ["email"] = NewEmail() }
            )
        );
        Assert.Contains("رابط تعيين كلمة المرور", created);
        Assert.Contains("يظهر هذا الرابط مرة واحدة فقط", created);
    }
}
