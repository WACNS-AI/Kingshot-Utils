using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Accounts;

public class AccountServiceTests
{
    private static ExternalIdentity Id(
        string provider,
        string key,
        string? email = null,
        bool verified = false,
        string? name = "Player One"
    ) => new(provider, key, name, email, verified, null);

    private static (SiteFactory F, AccountService Svc, IMySqlDb Db) Setup()
    {
        var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        return (f, new AccountService(db, TimeProvider.System), db);
    }

    private static UserAccount UserOf(SignInOutcome o) =>
        o switch
        {
            SignInOutcome.Created c => c.User,
            SignInOutcome.SignedIn s => s.User,
            _ => throw new Xunit.Sdk.XunitException($"Expected a user outcome, got {o}"),
        };

    [Fact]
    public async Task First_sign_in_creates_account_with_user_role()
    {
        var (f, svc, _) = Setup();
        using var _f = f;

        var outcome = await svc.SignInExternalAsync(Id("Google", "g1", "A@Example.com", true));

        var created = Assert.IsType<SignInOutcome.Created>(outcome);
        Assert.Equal(["user"], created.User.Roles);
        Assert.Equal("a@example.com", created.User.Email);
        Assert.True(created.User.EmailVerified);
        Assert.Equal(32, created.User.SecurityStamp.Length);
        Assert.Equal("Google", Assert.Single(created.User.Logins).Provider);
    }

    [Fact]
    public async Task Same_identity_signs_into_same_account()
    {
        var (f, svc, _) = Setup();
        using var _f = f;

        var first = UserOf(await svc.SignInExternalAsync(Id("Discord", "d1")));
        var second = await svc.SignInExternalAsync(Id("Discord", "d1"));

        Assert.Equal(first.Id, Assert.IsType<SignInOutcome.SignedIn>(second).User.Id);
    }

    [Fact]
    public async Task Sign_in_without_email_creates_account_with_null_email()
    {
        var (f, svc, _) = Setup();
        using var _f = f;

        var user = UserOf(await svc.SignInExternalAsync(Id("Facebook", "f1")));

        Assert.Null(user.Email);
        Assert.False(user.EmailVerified);
    }

    [Fact]
    public async Task New_identity_with_taken_verified_email_returns_EmailInUse()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        await svc.SignInExternalAsync(Id("Google", "g1", "a@example.com", true));

        var outcome = await svc.SignInExternalAsync(Id("Discord", "d1", "A@example.com", true));

        Assert.Equal(["Google"], Assert.IsType<SignInOutcome.EmailInUse>(outcome).ExistingProviders);
    }

    [Fact]
    public async Task Unverified_email_never_matches_existing_account()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        var first = UserOf(await svc.SignInExternalAsync(Id("Google", "g1", "a@example.com", true)));

        var second = await svc.SignInExternalAsync(Id("Facebook", "f1", "a@example.com", false));

        Assert.NotEqual(first.Id, Assert.IsType<SignInOutcome.Created>(second).User.Id);
    }

    [Fact]
    public async Task Two_unverified_accounts_may_share_an_email()
    {
        var (f, svc, _) = Setup();
        using var _f = f;

        var a = await svc.SignInExternalAsync(Id("Facebook", "f1", "a@example.com"));
        var b = await svc.SignInExternalAsync(Id("Facebook", "f2", "a@example.com"));

        Assert.IsType<SignInOutcome.Created>(a);
        Assert.IsType<SignInOutcome.Created>(b);
    }

    [Fact]
    public async Task Later_verified_email_replaces_unverified_primary()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Facebook", "f1", "old@example.com")));

        var result = await svc.LinkAsync(user.Id, Id("Google", "g1", "new@example.com", true));

        Assert.Equal(LinkResult.Linked, result);
        var after = (await svc.GetAsync(user.Id))!;
        Assert.Equal("new@example.com", after.Email);
        Assert.True(after.EmailVerified);
        Assert.Equal(2, after.Logins.Count);
    }

    [Fact]
    public async Task Link_identity_owned_by_other_account_returns_BelongsToAnotherAccount()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        var a = UserOf(await svc.SignInExternalAsync(Id("Google", "g1")));
        var b = UserOf(await svc.SignInExternalAsync(Id("Discord", "d1")));

        Assert.Equal(LinkResult.BelongsToAnotherAccount, await svc.LinkAsync(b.Id, Id("Google", "g1")));
        Assert.Equal(LinkResult.AlreadyLinkedHere, await svc.LinkAsync(a.Id, Id("Google", "g1")));
    }

    [Fact]
    public async Task Link_with_verified_email_of_other_account_returns_EmailInUse()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        await svc.SignInExternalAsync(Id("Google", "g1", "a@example.com", true));
        var b = UserOf(await svc.SignInExternalAsync(Id("Facebook", "f1")));

        Assert.Equal(LinkResult.EmailInUse, await svc.LinkAsync(b.Id, Id("Discord", "d1", "a@example.com", true)));
    }

    [Fact]
    public async Task Unlink_last_login_refused()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Google", "g1")));

        Assert.False(await svc.UnlinkAsync(user.Id, "Google"));
        Assert.Single((await svc.GetAsync(user.Id))!.Logins);

        await svc.LinkAsync(user.Id, Id("Discord", "d1"));
        Assert.True(await svc.UnlinkAsync(user.Id, "Google"));
        Assert.Equal("Discord", Assert.Single((await svc.GetAsync(user.Id))!.Logins).Provider);
    }

    [Fact]
    public async Task SetPrimaryEmailFrom_switches_to_login_email()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Facebook", "f1", "fb@example.com")));
        await svc.LinkAsync(user.Id, Id("Google", "g1", "g@example.com", true));
        Assert.Equal("g@example.com", (await svc.GetAsync(user.Id))!.Email);

        Assert.True(await svc.SetPrimaryEmailFromAsync(user.Id, "Facebook"));

        var after = (await svc.GetAsync(user.Id))!;
        Assert.Equal("fb@example.com", after.Email);
        Assert.False(after.EmailVerified);
    }

    [Fact]
    public async Task Delete_removes_user_and_logins()
    {
        var (f, svc, db) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Google", "g1")));

        await svc.DeleteAsync(user.Id);

        Assert.Null(await svc.GetAsync(user.Id));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM user_logins"));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM user_roles"));
    }

    [Fact]
    public async Task Delete_scrubs_refresh_history_and_frees_the_ip_allowance()
    {
        var (f, svc, db) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Google", "g1")));
        var other = UserOf(await svc.SignInExternalAsync(Id("Google", "g2")));
        var now = DateTime.UtcNow;
        await db.ExecuteAsync(
            "INSERT INTO refresh_log (resource_key, user_id, ip, requested_utc, outcome) VALUES ('player:governor:1', @u, '203.0.113.9', @now, 'ok'), ('player:governor:2', @o, '203.0.113.9', @now, 'ok')",
            new
            {
                u = user.Id,
                o = other.Id,
                now,
            }
        );
        await db.ExecuteAsync(
            "INSERT INTO stored_resources (resource_key, kind, payload, status, fetched_utc, data_age_seconds, refreshed_by_user_id) VALUES ('player:governor:1', 'player', '{}', 'ok', @now, 0, @u), ('player:governor:2', 'player', '{}', 'ok', @now, 0, @o)",
            new
            {
                u = user.Id,
                o = other.Id,
                now,
            }
        );

        await svc.DeleteAsync(user.Id);

        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM refresh_log WHERE user_id = @id", new { id = user.Id }));
        Assert.Equal(
            0,
            await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM stored_resources WHERE refreshed_by_user_id = @id", new { id = user.Id })
        );
        // The scrubbed row has no IP any more, so a guest from 203.0.113.9 is not charged for it.
        Assert.Equal(
            0,
            await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM refresh_log WHERE user_id IS NULL AND ip <=> '203.0.113.9' AND resource_key = 'player:governor:1'"
            )
        );
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM refresh_log WHERE resource_key = 'player:governor:1'"));
        // Other users' history is untouched.
        Assert.Equal(
            1,
            await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM refresh_log WHERE user_id = @id AND ip = '203.0.113.9'",
                new { id = other.Id }
            )
        );
        Assert.Equal(
            1,
            await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM stored_resources WHERE refreshed_by_user_id = @id",
                new { id = other.Id }
            )
        );
    }

    [Fact]
    public async Task Banned_user_sign_in_returns_Banned()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Google", "g1")));

        await svc.SetBannedAsync(user.Id, true);

        Assert.IsType<SignInOutcome.Banned>(await svc.SignInExternalAsync(Id("Google", "g1")));
        Assert.Null(await svc.GetStampAsync(user.Id));

        await svc.SetBannedAsync(user.Id, false);
        Assert.IsType<SignInOutcome.SignedIn>(await svc.SignInExternalAsync(Id("Google", "g1")));
    }

    [Fact]
    public async Task Ban_rotates_security_stamp()
    {
        var (f, svc, db) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Google", "g1")));

        await svc.SetBannedAsync(user.Id, true);

        var stamp = await db.ExecuteScalarAsync<string>("SELECT security_stamp FROM users WHERE id = @id", new { id = user.Id });
        Assert.NotNull(stamp);
        Assert.NotEqual(user.SecurityStamp, stamp);
    }

    [Fact]
    public async Task Linking_second_identity_of_same_provider_returns_ProviderAlreadyLinked()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Google", "g1")));

        Assert.Equal(LinkResult.ProviderAlreadyLinked, await svc.LinkAsync(user.Id, Id("Google", "g2")));

        var after = (await svc.GetAsync(user.Id))!;
        Assert.Equal("Google", Assert.Single(after.Logins).Provider);
    }

    [Fact]
    public async Task Unlink_clears_primary_email_that_came_from_removed_login()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Google", "g1", "old@example.com", true)));
        await svc.LinkAsync(user.Id, Id("Discord", "d1", "dis@example.com"));

        Assert.True(await svc.UnlinkAsync(user.Id, "Google"));

        var after = (await svc.GetAsync(user.Id))!;
        Assert.Equal("dis@example.com", after.Email);
        Assert.False(after.EmailVerified);
        // The freed verified email no longer blocks a new sign-in.
        Assert.IsType<SignInOutcome.Created>(await svc.SignInExternalAsync(Id("Google", "g9", "old@example.com", true)));
    }

    [Fact]
    public async Task Unlink_with_no_remaining_email_nulls_primary()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Google", "g1", "old@example.com", true)));
        await svc.LinkAsync(user.Id, Id("Discord", "d1"));

        Assert.True(await svc.UnlinkAsync(user.Id, "Google"));

        var after = (await svc.GetAsync(user.Id))!;
        Assert.Null(after.Email);
        Assert.False(after.EmailVerified);
    }

    [Fact]
    public async Task Existing_login_signing_in_verified_upgrades_unverified_primary()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        var user = UserOf(await svc.SignInExternalAsync(Id("Discord", "d1", "a@example.com", false)));
        Assert.False(user.EmailVerified);

        var again = UserOf(await svc.SignInExternalAsync(Id("Discord", "d1", "a@example.com", true)));

        Assert.Equal(user.Id, again.Id);
        Assert.True(again.EmailVerified);
        Assert.True(again.Logins.Single().EmailVerified);
    }

    [Fact]
    public async Task Existing_login_verified_email_owned_by_other_account_does_not_fail_sign_in()
    {
        var (f, svc, _) = Setup();
        using var _f = f;
        await svc.SignInExternalAsync(Id("Google", "g1", "a@example.com", true));
        var user = UserOf(await svc.SignInExternalAsync(Id("Discord", "d1", "mine@example.com", false)));

        var again = UserOf(await svc.SignInExternalAsync(Id("Discord", "d1", "a@example.com", true)));

        Assert.Equal(user.Id, again.Id);
        Assert.Equal("mine@example.com", again.Email);
    }

    [Fact]
    public async Task Overlong_email_is_treated_as_absent()
    {
        var (f, svc, _) = Setup();
        using var _f = f;

        var user = UserOf(await svc.SignInExternalAsync(Id("Google", "g1", new string('a', 250) + "@example.com", true)));

        Assert.Null(user.Email);
    }

    [Fact]
    public async Task Concurrent_first_sign_ins_create_one_user()
    {
        var (f, svc, db) = Setup();
        using var _f = f;

        var outcomes = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => Task.Run(() => svc.SignInExternalAsync(Id("Google", "race"))))
        );

        Assert.All(outcomes, o => Assert.True(o is SignInOutcome.Created or SignInOutcome.SignedIn));
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM users"));
        Assert.Equal(1, outcomes.Count(o => o is SignInOutcome.Created));
    }
}
