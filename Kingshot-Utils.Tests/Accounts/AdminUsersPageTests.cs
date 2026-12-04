using Kingshot_Utils.Features.Plans;
using System.Net;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Accounts;

public class AdminUsersPageTests
{
    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static async Task<long> AddUserAsync(SiteFactory f, string key, string name, string? email = null, bool verified = false)
    {
        var outcome = await f
            .Services.GetRequiredService<AccountService>()
            .SignInExternalAsync(new ExternalIdentity("Google", key, name, email, verified, null));
        return ((SignInOutcome.Created)outcome).User.Id;
    }

    private static string Loc(HttpResponseMessage res) => res.Headers.Location!.ToString();

    private static async Task<string> BodyAsync(HttpResponseMessage res) => await res.Content.ReadAsStringAsync();

    private static async Task<UserSession> OwnerAccountAsync(SiteFactory f, string key = "owner-g")
    {
        var s = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", key, name: "Owner Olga"));
        var res = await s.PostFormAsync("/admin/claim", "/admin/claim", new() { ["password"] = AdminSession.OwnerPassword });
        Assert.Equal("/admin", Loc(res));
        return s;
    }

    [Fact]
    public async Task Requires_owner()
    {
        using var f = NewFactory();
        var anon = await new UserSession(f).GetAsync("/admin/users");
        Assert.Equal(HttpStatusCode.Redirect, anon.StatusCode);
        Assert.StartsWith("/signin", Loc(anon));

        // A signed-in non-owner is sent to the claim form while no owner exists, and refused once one does.
        var user = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plain", name: "Plain"));
        Assert.Equal("/admin/claim", Loc(await user.GetAsync("/admin/users")));
        await OwnerAccountAsync(f);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/admin/plans")).StatusCode);

        var id = await AddUserAsync(f, "victim", "Victim");
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await user.PostFormAsync("/account", $"/admin/users/{id}/ban", new() { ["banned"] = "true" })).StatusCode
        );
        Assert.Null((await f.Services.GetRequiredService<AccountService>().GetAsync(id))!.BannedUtc);
    }

    [Fact]
    public async Task Search_by_email_and_name()
    {
        using var f = NewFactory();
        await AddUserAsync(f, "a", "Aldric Stone", "aldric@example.com", true);
        await AddUserAsync(f, "b", "Brynn Vale", "brynn@mail.test", false);
        await AddUserAsync(f, "c", "Cael 100%", null);
        var owner = await AdminSession.SignedInAsync(f);

        var byName = await BodyAsync(await owner.GetAsync("/admin/users?q=aldric"));
        Assert.Contains("Aldric Stone", byName);
        Assert.DoesNotContain("Brynn Vale", byName);

        var byEmail = await BodyAsync(await owner.GetAsync("/admin/users?q=mail.test"));
        Assert.Contains("Brynn Vale", byEmail);
        Assert.DoesNotContain("Aldric Stone", byEmail);

        // Wildcards in the search are literal.
        var literal = await BodyAsync(await owner.GetAsync("/admin/users?q=100%25"));
        Assert.Contains("Cael 100%", literal);
        Assert.DoesNotContain("Aldric Stone", literal);
        Assert.Contains("data-users-empty", await BodyAsync(await owner.GetAsync("/admin/users?q=%25%25zzz")));
        // An underscore is not a one-character wildcard: "a_d" would match "Aldric" if it were.
        Assert.Contains("data-users-empty", await BodyAsync(await owner.GetAsync("/admin/users?q=a_d")));

        Assert.Contains("data-users-count=\"3\"", await BodyAsync(await owner.GetAsync("/admin/users")));
    }

    [Fact]
    public async Task Shows_verified_badge()
    {
        using var f = NewFactory();
        var verifiedId = await AddUserAsync(f, "a", "Verified Vera", "vera@example.com", true);
        var unverifiedId = await AddUserAsync(f, "b", "Unverified Ugo", "ugo@example.com", false);
        var owner = await AdminSession.SignedInAsync(f);

        var html = await BodyAsync(await owner.GetAsync("/admin/users"));
        var vera = html[html.IndexOf($"data-user-row=\"{verifiedId}\"", StringComparison.Ordinal)..];
        vera = vera[..vera.IndexOf("</li>", StringComparison.Ordinal)];
        Assert.Contains("data-email-verified=\"true\"", vera);
        var ugo = html[html.IndexOf($"data-user-row=\"{unverifiedId}\"", StringComparison.Ordinal)..];
        ugo = ugo[..ugo.IndexOf("</li>", StringComparison.Ordinal)];
        Assert.Contains("data-email-verified=\"false\"", ugo);
    }

    [Fact]
    public async Task Emails_are_never_on_public_pages()
    {
        using var f = NewFactory();
        await AddUserAsync(f, "a", "Aldric Stone", "secret.mail@example.com", true);
        var anon = f.CreateClient();
        foreach (var url in new[] { "/", "/plans", "/privacy", "/privacy/delete-data" })
        {
            Assert.DoesNotContain("secret.mail@example.com", await anon.GetStringAsync(url));
        }
    }

    [Fact]
    public async Task Assign_plan_with_end_date()
    {
        using var f = NewFactory();
        var uid = await AddUserAsync(f, "a", "Aldric");
        var plans = f.Services.GetRequiredService<PlanService>();
        var supporter = (await plans.ListAsync()).Single(p => p.Key == "supporter");
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/users",
            $"/admin/users/{uid}/plan",
            new()
            {
                ["planId"] = supporter.Id.ToString(),
                ["endDate"] = "2099-01-31",
                ["note"] = "gift",
                ["q"] = "Aldric",
            }
        );
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/admin/users?q=Aldric&done=planned", Loc(res));

        Assert.Equal("supporter", (await plans.EffectiveFor(uid)).Key);
        var assignment = (await plans.AssignmentFor(uid))!;
        Assert.Equal(new DateTime(2099, 2, 1, 0, 0, 0, DateTimeKind.Utc), assignment.EndsUtc);
        Assert.Equal("gift", assignment.Note);

        var html = await BodyAsync(await owner.GetAsync("/admin/users"));
        Assert.Contains("data-user-plan=\"supporter\"", html);
        Assert.Contains("data-admin-done", await BodyAsync(await owner.GetAsync("/admin/users?done=planned")));

        var end = await owner.PostFormAsync("/admin/users", $"/admin/users/{uid}/plan/end", new());
        Assert.Equal("/admin/users?done=planended", Loc(end));
        Assert.Equal("free", (await plans.EffectiveFor(uid)).Key);
    }

    [Theory]
    [InlineData("not-a-date")]
    [InlineData("2001-01-01")]
    public async Task Assign_plan_with_a_bad_or_past_end_date_changes_nothing(string endDate)
    {
        using var f = NewFactory();
        var uid = await AddUserAsync(f, "a", "Aldric");
        var plans = f.Services.GetRequiredService<PlanService>();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/users",
            $"/admin/users/{uid}/plan",
            new() { ["planId"] = (await plans.ListAsync())[1].Id.ToString(), ["endDate"] = endDate }
        );
        Assert.Equal("/admin/users?error=date", Loc(res));
        Assert.Null(await plans.AssignmentFor(uid));
    }

    [Fact]
    public async Task Users_page_shows_refresh_count()
    {
        using var f = NewFactory();
        var busy = await AddUserAsync(f, "a", "Busy Bea");
        var idle = await AddUserAsync(f, "b", "Idle Ian");
        var db = f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>();
        var now = DateTime.UtcNow;
        async Task Log(long user, DateTime at, string outcome) =>
            await db.ExecuteAsync(
                "INSERT INTO refresh_log (resource_key, user_id, ip, requested_utc, outcome) VALUES ('player:governor:12345', @user, NULL, @at, @outcome)",
                new
                {
                    user,
                    at,
                    outcome,
                }
            );
        await Log(busy, now.AddHours(-1), "ok");
        await Log(busy, now.AddHours(-2), "failed");
        await Log(busy, now.AddHours(-3), "toosoon"); // never reached the API: not a refresh
        await Log(busy, now.AddHours(-4), "pending"); // reached the API and spent quota, like the cap counts it
        await Log(busy, now.AddHours(-5), "notfound");
        await Log(busy, now.AddHours(-30), "ok"); // outside the 24 hours
        var owner = await AdminSession.SignedInAsync(f);

        var html = await BodyAsync(await owner.GetAsync("/admin/users"));
        var bea = html[html.IndexOf($"data-user-row=\"{busy}\"", StringComparison.Ordinal)..];
        bea = bea[..bea.IndexOf("</li>", StringComparison.Ordinal)];
        Assert.Contains("data-user-refreshes=\"4\"", bea);
        var ian = html[html.IndexOf($"data-user-row=\"{idle}\"", StringComparison.Ordinal)..];
        ian = ian[..ian.IndexOf("</li>", StringComparison.Ordinal)];
        Assert.Contains("data-user-refreshes=\"0\"", ian);
    }

    [Fact]
    public async Task Huge_page_numbers_are_clamped_not_a_500()
    {
        using var f = NewFactory();
        await AddUserAsync(f, "a", "Aldric");
        var owner = await AdminSession.SignedInAsync(f);
        foreach (var page in new[] { "2147483647", "-5", "0" })
        {
            var res = await owner.GetAsync("/admin/users?page=" + page);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Contains("Aldric", await BodyAsync(res));
        }
    }

    [Fact]
    public async Task Absurd_end_year_is_a_validation_error_not_a_500()
    {
        using var f = NewFactory();
        var uid = await AddUserAsync(f, "a", "Aldric");
        var plans = f.Services.GetRequiredService<PlanService>();
        var owner = await AdminSession.SignedInAsync(f);
        var res = await owner.PostFormAsync(
            "/admin/users",
            $"/admin/users/{uid}/plan",
            new() { ["planId"] = (await plans.ListAsync())[1].Id.ToString(), ["endDate"] = "9999-12-31" }
        );
        Assert.Equal("/admin/users?error=date", Loc(res));
        Assert.Null(await plans.AssignmentFor(uid));
    }

    [Fact]
    public async Task Plan_expiry_times_are_marked_utc()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "z1", name: "Zed"));
        var plans = f.Services.GetRequiredService<PlanService>();
        await plans.AssignAsync(s.UserId!.Value, (await plans.ListAsync())[1].Id, DateTime.UtcNow.AddDays(5), null, null);

        var stamp = new System.Text.RegularExpressions.Regex("<time datetime=\"([^\"]+)\"");
        var account = await BodyAsync(await s.GetAsync("/account"));
        var accountPlan = account[account.IndexOf("data-account-plan-ends", StringComparison.Ordinal)..];
        Assert.Matches(@"(Z|\+00:00)$", stamp.Match(accountPlan).Groups[1].Value);

        var owner = await AdminSession.SignedInAsync(f);
        var users = await BodyAsync(await owner.GetAsync("/admin/users"));
        var planLine = users[users.IndexOf("data-user-plan-line", StringComparison.Ordinal)..];
        Assert.Matches(@"(Z|\+00:00)$", stamp.Match(planLine).Groups[1].Value);
    }

    [Fact]
    public async Task Stale_session_of_the_former_owner_cannot_take_ownership_back()
    {
        using var f = NewFactory();
        var first = await OwnerAccountAsync(f);
        // A second session of the same account, signed in while it was still owner: it keeps the owner claim after the transfer.
        var stale = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "owner-g", name: "Owner Olga"));
        var targetId = await AddUserAsync(f, "t", "Tamsin Reed");
        var accounts = f.Services.GetRequiredService<AccountService>();
        var stampBefore = (await accounts.GetAsync(first.UserId!.Value))!.SecurityStamp;

        Assert.Equal(
            "/account?r=transferred",
            Loc(await first.PostFormAsync("/admin/users", $"/admin/users/{targetId}/owner", new() { ["confirm"] = "TRANSFER" }))
        );
        Assert.NotEqual(stampBefore, (await accounts.GetAsync(first.UserId!.Value))!.SecurityStamp);

        var res = await stale.PostFormAsync("/account", $"/admin/users/{stale.UserId}/owner", new() { ["confirm"] = "TRANSFER" });
        Assert.NotEqual(HttpStatusCode.OK, res.StatusCode);
        Assert.True(await accounts.IsOwnerAsync(targetId));
        Assert.False(await accounts.IsOwnerAsync(stale.UserId!.Value));
        Assert.Equal(1, await CountOwnersAsync(f));
    }

    [Fact]
    public async Task Ban_and_unban()
    {
        using var f = NewFactory();
        var uid = await AddUserAsync(f, "a", "Aldric");
        var accounts = f.Services.GetRequiredService<AccountService>();
        var owner = await AdminSession.SignedInAsync(f);

        var ban = await owner.PostFormAsync("/admin/users", $"/admin/users/{uid}/ban", new() { ["banned"] = "true" });
        Assert.Equal("/admin/users?done=banned", Loc(ban));
        Assert.NotNull((await accounts.GetAsync(uid))!.BannedUtc);
        Assert.Contains("data-banned-badge", await BodyAsync(await owner.GetAsync("/admin/users")));

        var unban = await owner.PostFormAsync("/admin/users", $"/admin/users/{uid}/ban", new() { ["banned"] = "false" });
        Assert.Equal("/admin/users?done=unbanned", Loc(unban));
        Assert.Null((await accounts.GetAsync(uid))!.BannedUtc);
    }

    [Fact]
    public async Task Banning_the_owner_shows_a_friendly_error_not_a_500()
    {
        using var f = NewFactory();
        var s = await OwnerAccountAsync(f);
        var res = await s.PostFormAsync("/admin/users", $"/admin/users/{s.UserId}/ban", new() { ["banned"] = "true" });
        Assert.Equal("/admin/users?error=owner", Loc(res));
        var html = await BodyAsync(await s.GetAsync("/admin/users?error=owner"));
        Assert.Contains("data-admin-error=\"owner\"", html);
        Assert.Null((await f.Services.GetRequiredService<AccountService>().GetAsync(s.UserId!.Value))!.BannedUtc);
    }

    [Fact]
    public async Task Unknown_codes_in_the_query_are_not_rendered()
    {
        using var f = NewFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await BodyAsync(await owner.GetAsync("/admin/users?done=<script>&error=nope"));
        Assert.DoesNotContain("data-admin-done", html);
        Assert.DoesNotContain("data-admin-error", html);
    }

    [Fact]
    public async Task Delete_user_works_and_refuses_the_owner()
    {
        using var f = NewFactory();
        var uid = await AddUserAsync(f, "a", "Aldric");
        var owner = await OwnerAccountAsync(f);
        var accounts = f.Services.GetRequiredService<AccountService>();

        Assert.Equal("/admin/users?done=deleted", Loc(await owner.PostFormAsync("/admin/users", $"/admin/users/{uid}/delete", new())));
        Assert.Null(await accounts.GetAsync(uid));
        Assert.Equal(
            "/admin/users?error=deleteowner",
            Loc(await owner.PostFormAsync("/admin/users", $"/admin/users/{owner.UserId}/delete", new()))
        );
        Assert.NotNull(await accounts.GetAsync(owner.UserId!.Value));
    }

    // ------------------------------------------------------ ownership transfer --
    [Fact]
    public async Task Owner_account_can_make_another_account_owner_and_loses_the_role_at_once()
    {
        using var f = NewFactory();
        var s = await OwnerAccountAsync(f);
        var targetId = await AddUserAsync(f, "t", "Tamsin Reed");
        var accounts = f.Services.GetRequiredService<AccountService>();

        // The page offers the action to an owner account.
        Assert.Contains($"action=\"/admin/users/{targetId}/owner\"", await BodyAsync(await s.GetAsync("/admin/users")));

        var res = await s.PostFormAsync("/admin/users", $"/admin/users/{targetId}/owner", new() { ["confirm"] = "TRANSFER" });
        Assert.Equal("/account?r=transferred", Loc(res));
        Assert.True(await accounts.IsOwnerAsync(targetId));
        Assert.False(await accounts.IsOwnerAsync(s.UserId!.Value));
        Assert.Equal(["user"], (await accounts.GetAsync(s.UserId!.Value))!.Roles);

        // The cookie was re-issued without the role: admin pages are closed to the former owner on the very next request.
        Assert.Equal(HttpStatusCode.Forbidden, (await s.GetAsync("/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s.GetAsync("/account?r=transferred")).StatusCode);
    }

    [Fact]
    public async Task Typing_the_display_name_also_confirms()
    {
        using var f = NewFactory();
        var s = await OwnerAccountAsync(f);
        var targetId = await AddUserAsync(f, "t", "Tamsin Reed");

        var res = await s.PostFormAsync("/admin/users", $"/admin/users/{targetId}/owner", new() { ["confirm"] = "tamsin reed" });
        Assert.Equal("/account?r=transferred", Loc(res));
        Assert.True(await f.Services.GetRequiredService<AccountService>().IsOwnerAsync(targetId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("transfer")]
    public async Task Wrong_confirmation_moves_nothing(string confirm)
    {
        using var f = NewFactory();
        var s = await OwnerAccountAsync(f);
        var targetId = await AddUserAsync(f, "t", "Tamsin Reed");
        var accounts = f.Services.GetRequiredService<AccountService>();

        var res = await s.PostFormAsync("/admin/users", $"/admin/users/{targetId}/owner", new() { ["confirm"] = confirm });
        Assert.Equal("/admin/users?error=confirm", Loc(res));
        Assert.True(await accounts.IsOwnerAsync(s.UserId!.Value));
        Assert.False(await accounts.IsOwnerAsync(targetId));
    }

    [Fact]
    public async Task Transfer_to_a_banned_or_missing_account_or_to_self_is_refused_with_an_error()
    {
        using var f = NewFactory();
        var s = await OwnerAccountAsync(f);
        var accounts = f.Services.GetRequiredService<AccountService>();
        var banned = await AddUserAsync(f, "b", "Banned Bo");
        await accounts.SetBannedAsync(banned, true);

        Assert.Equal(
            "/admin/users?error=transfer",
            Loc(await s.PostFormAsync("/admin/users", $"/admin/users/{banned}/owner", new() { ["confirm"] = "TRANSFER" }))
        );
        Assert.Equal(
            "/admin/users?error=missing",
            Loc(await s.PostFormAsync("/admin/users", "/admin/users/987654/owner", new() { ["confirm"] = "TRANSFER" }))
        );
        Assert.Equal(
            "/admin/users?error=transfer",
            Loc(await s.PostFormAsync("/admin/users", $"/admin/users/{s.UserId}/owner", new() { ["confirm"] = "TRANSFER" }))
        );
        Assert.True(await accounts.IsOwnerAsync(s.UserId!.Value));
    }

    [Fact]
    public async Task Break_glass_visitor_moves_ownership_from_the_current_owner()
    {
        using var f = NewFactory();
        var ownerAccount = await OwnerAccountAsync(f);
        var targetId = await AddUserAsync(f, "t", "Tamsin Reed");
        var accounts = f.Services.GetRequiredService<AccountService>();
        var breakGlass = await AdminSession.SignedInAsync(f);

        var res = await breakGlass.PostFormAsync("/admin/users", $"/admin/users/{targetId}/owner", new() { ["confirm"] = "TRANSFER" });
        Assert.Equal("/admin/users?done=owner", Loc(res));
        Assert.True(await accounts.IsOwnerAsync(targetId));
        Assert.False(await accounts.IsOwnerAsync(ownerAccount.UserId!.Value));
        Assert.Equal(1, await CountOwnersAsync(f));
        // The break-glass visitor keeps admin access through the password cookie.
        Assert.Equal(HttpStatusCode.OK, (await breakGlass.GetAsync("/admin/users")).StatusCode);
    }

    [Fact]
    public async Task Break_glass_visitor_can_assign_ownership_when_no_account_is_owner()
    {
        using var f = NewFactory();
        var targetId = await AddUserAsync(f, "t", "Tamsin Reed");
        var accounts = f.Services.GetRequiredService<AccountService>();
        Assert.False(await accounts.OwnerExistsAsync());
        var breakGlass = await AdminSession.SignedInAsync(f);

        var res = await breakGlass.PostFormAsync("/admin/users", $"/admin/users/{targetId}/owner", new() { ["confirm"] = "TRANSFER" });
        Assert.Equal("/admin/users?done=owner", Loc(res));
        Assert.True(await accounts.IsOwnerAsync(targetId));
        Assert.Equal(1, await CountOwnersAsync(f));
    }

    [Fact]
    public async Task Account_holding_the_break_glass_cookie_can_take_ownership_and_gets_the_role_at_once()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "me", name: "Me Myself"));
        await s.PostFormAsync("/admin/login", "/admin/login", new() { ["password"] = AdminSession.OwnerPassword });
        var accounts = f.Services.GetRequiredService<AccountService>();

        var res = await s.PostFormAsync("/admin/users", $"/admin/users/{s.UserId}/owner", new() { ["confirm"] = "TRANSFER" });
        Assert.Equal("/admin/users?done=owner", Loc(res));
        Assert.True(await accounts.IsOwnerAsync(s.UserId!.Value));
        Assert.Contains("data-owner-badge", await BodyAsync(await s.GetAsync("/admin/users")));
    }

    [Fact]
    public async Task Make_owner_requires_the_owner_policy()
    {
        using var f = NewFactory();
        var user = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plain", name: "Plain"));
        var targetId = await AddUserAsync(f, "t", "Tamsin Reed");
        await OwnerAccountAsync(f);

        var res = await user.PostFormAsync("/account", $"/admin/users/{targetId}/owner", new() { ["confirm"] = "TRANSFER" });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.False(await f.Services.GetRequiredService<AccountService>().IsOwnerAsync(targetId));
    }

    private static Task<long> CountOwnersAsync(SiteFactory f) =>
        f
            .Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>()
            .ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.role_key = 'owner'")!;
}
