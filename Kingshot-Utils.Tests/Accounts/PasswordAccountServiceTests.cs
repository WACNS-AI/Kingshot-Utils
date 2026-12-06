using System.Security.Cryptography;
using System.Text;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static Kingshot_Utils.Tests.Accounts.PasswordKit;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>The email + password credential rules, against a real database and a clock the test moves.</summary>
public class PasswordAccountServiceTests : IClassFixture<SiteFactory>
{
    private readonly SiteFactory _site;
    private readonly IMySqlDb _db;
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
    private readonly PasswordAccountService _svc;
    private readonly AccountService _accounts;
    private readonly ISiteSettingsService _settings;

    public PasswordAccountServiceTests(SiteFactory site)
    {
        _site = site;
        _db = site.Services.GetRequiredService<IMySqlDb>();
        _settings = site.Services.GetRequiredService<ISiteSettingsService>();
        _accounts = new AccountService(_db, _clock);
        _svc = new PasswordAccountService(_db, _settings, _accounts, _clock);
    }

    private sealed class CredRow
    {
        public string Email { get; set; } = "";
        public string? Hash { get; set; }
    }

    private async Task DefaultsAsync() => await _settings.SaveAsync(new SiteSettings());

    // ------------------------------------------------------------ hashing --
    [Fact]
    public void Hash_round_trips_and_is_salted_and_in_the_library_format()
    {
        var password = NewPassword();
        var a = PasswordAccountService.Hash(password);
        var b = PasswordAccountService.Hash(password);
        Assert.NotEqual(a, b); // salted
        Assert.DoesNotContain(password, a);
        Assert.StartsWith("AQAAAA", a); // ASP.NET Core Identity v3: format marker 0x01, PRF HMAC-SHA512
        Assert.True(PasswordAccountService.Verify(a, password, out var rehash));
        Assert.False(rehash);
        Assert.False(PasswordAccountService.Verify(a, password + "x", out _));
    }

    [Fact]
    public void A_hash_made_with_fewer_rounds_verifies_and_asks_to_be_rehashed()
    {
        var weaker = new PasswordHasher<object>(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions { IterationCount = 10_000 }));
        var password = NewPassword();
        var old = weaker.HashPassword(null!, password);
        Assert.True(PasswordAccountService.Verify(old, password, out var rehash));
        Assert.True(rehash);
        Assert.True(PasswordAccountService.IterationCount >= 100_000);
    }

    [Fact]
    public void Tokens_are_hashed_with_sha256_hex()
    {
        var token = "abc";
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token))), PasswordAccountService.HashToken(token));
        Assert.Equal(64, PasswordAccountService.HashToken(token).Length);
    }

    // ------------------------------------------------------- create + link --
    [Fact]
    public async Task Create_reserves_the_email_issues_one_link_and_stores_only_hashes()
    {
        await DefaultsAsync();
        var email = NewEmail();
        var created = await _svc.CreateAccountAsync("  Claude Test  ", email.ToUpperInvariant(), null);

        Assert.Equal(CreateAccountStatus.Created, created.Status);
        Assert.Equal(43, created.Link!.Token.Length);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddHours(24), created.Link.ExpiresUtc);
        var user = await _accounts.GetAsync(created.UserId!.Value);
        Assert.Equal("Claude Test", user!.DisplayName);
        Assert.Equal(["user"], user.Roles);
        Assert.Empty(user.Logins);
        Assert.Equal(email, user.Email);
        Assert.False(user.EmailVerified);
        Assert.False(user.HasPassword);
        Assert.Equal(email, user.PasswordEmail);

        // The email is normalized in the credential row; the token is nowhere in the database, its hash is.
        var row = await _db.QuerySingleOrDefaultAsync<CredRow>("SELECT email AS Email, password_hash AS Hash FROM user_passwords WHERE user_id = @id", new { id = created.UserId });
        Assert.Equal(email, row!.Email);
        Assert.Null(row.Hash);
        var stored = await _db.QueryAsync<string>("SELECT token_hash FROM password_links WHERE user_id = @id", new { id = created.UserId });
        Assert.Equal([PasswordAccountService.HashToken(created.Link.Token)], stored);
        Assert.DoesNotContain(created.Link.Token, stored[0]);
    }

    [Fact]
    public async Task Create_refuses_bad_input_and_a_taken_email_whatever_its_case()
    {
        await DefaultsAsync();
        var email = NewEmail();
        Assert.Equal(CreateAccountStatus.Created, (await _svc.CreateAccountAsync("A", email, null)).Status);
        Assert.Equal(CreateAccountStatus.EmailTaken, (await _svc.CreateAccountAsync("B", email.ToUpperInvariant(), null)).Status);
        Assert.Equal(CreateAccountStatus.EmailTaken, (await _svc.CreateAccountAsync("B", $" {email} ", null)).Status);
        Assert.Equal(CreateAccountStatus.InvalidEmail, (await _svc.CreateAccountAsync("C", "not-an-email", null)).Status);
        Assert.Equal(CreateAccountStatus.InvalidName, (await _svc.CreateAccountAsync("   ", NewEmail(), null)).Status);
        Assert.Equal(CreateAccountStatus.InvalidName, (await _svc.CreateAccountAsync(new string('x', 101), NewEmail(), null)).Status);
    }

    [Fact]
    public async Task A_link_sets_the_password_once_and_the_account_then_signs_in()
    {
        await DefaultsAsync();
        var email = NewEmail();
        var created = await _svc.CreateAccountAsync("Once", email, null);
        var before = (await _accounts.GetAsync(created.UserId!.Value))!.SecurityStamp;

        Assert.NotNull(await _svc.PeekLinkAsync(created.Link!.Token));
        Assert.Equal(PasswordSignInStatus.Unknown, (await _svc.SignInAsync(email, NewPassword())).Status); // no password yet

        var password = NewPassword();
        var set = await _svc.SetPasswordWithLinkAsync(created.Link.Token, password, password);
        Assert.Equal(SetPasswordStatus.Set, set.Status);
        Assert.NotEqual(before, set.User!.SecurityStamp); // other sessions end
        Assert.True(set.User.HasPassword);

        // Single use.
        Assert.Null(await _svc.PeekLinkAsync(created.Link.Token));
        var again = await _svc.SetPasswordWithLinkAsync(created.Link.Token, NewPassword(), "x");
        Assert.Equal(SetPasswordStatus.LinkInvalid, again.Status);

        // The hash is stored, never the password; sign-in works with any letter case of the email.
        var hash = await _db.QuerySingleOrDefaultAsync<string>("SELECT password_hash FROM user_passwords WHERE user_id = @id", new { id = created.UserId });
        Assert.DoesNotContain(password, hash);
        var signIn = await _svc.SignInAsync(email.ToUpperInvariant(), password);
        Assert.Equal(PasswordSignInStatus.Success, signIn.Status);
        Assert.Equal(created.UserId, signIn.User!.Id);
    }

    [Fact]
    public async Task Two_simultaneous_redemptions_of_one_link_have_one_winner()
    {
        await DefaultsAsync();
        var created = await _svc.CreateAccountAsync("Race", NewEmail(), null);
        var results = await Task.WhenAll(
            Enumerable
                .Range(0, 4)
                .Select(_ =>
                {
                    var p = NewPassword();
                    return Task.Run(() => _svc.SetPasswordWithLinkAsync(created.Link!.Token, p, p));
                })
        );
        Assert.Equal(1, results.Count(r => r.Status == SetPasswordStatus.Set));
        Assert.Equal(3, results.Count(r => r.Status == SetPasswordStatus.LinkInvalid));
    }

    [Fact]
    public async Task A_link_expires_after_the_configured_hours()
    {
        await _settings.SaveAsync(new SiteSettings { SetPasswordLinkHours = 2 });
        var created = await _svc.CreateAccountAsync("Late", NewEmail(), null);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddHours(2), created.Link!.ExpiresUtc);

        _clock.Advance(TimeSpan.FromMinutes(119));
        Assert.NotNull(await _svc.PeekLinkAsync(created.Link.Token));
        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Null(await _svc.PeekLinkAsync(created.Link.Token));
        var p = NewPassword();
        Assert.Equal(SetPasswordStatus.LinkInvalid, (await _svc.SetPasswordWithLinkAsync(created.Link.Token, p, p)).Status);
        await DefaultsAsync();
    }

    [Fact]
    public async Task A_new_link_replaces_the_old_and_revoking_ends_the_current_one()
    {
        await DefaultsAsync();
        var created = await _svc.CreateAccountAsync("Replace", NewEmail(), null);
        var second = await _svc.IssueLinkAsync(created.UserId!.Value, null);
        Assert.Null(await _svc.PeekLinkAsync(created.Link!.Token)); // replaced
        Assert.NotNull(await _svc.PeekLinkAsync(second!.Token));

        Assert.Equal(1, await _svc.RevokeLinksAsync(created.UserId.Value));
        Assert.Null(await _svc.PeekLinkAsync(second.Token));
        var p = NewPassword();
        Assert.Equal(SetPasswordStatus.LinkInvalid, (await _svc.SetPasswordWithLinkAsync(second.Token, p, p)).Status);
        Assert.Null(await _svc.IssueLinkAsync(long.MaxValue, null)); // an account with no email sign-in has no link
    }

    [Fact]
    public async Task A_weak_password_or_a_typo_does_not_burn_the_link()
    {
        await DefaultsAsync();
        var email = NewEmail();
        var created = await _svc.CreateAccountAsync("Careful", email, null);
        var token = created.Link!.Token;

        Assert.Equal(PasswordProblem.TooShort, (await _svc.SetPasswordWithLinkAsync(token, "short", "short")).Problem);
        Assert.Equal(PasswordProblem.Common, (await _svc.SetPasswordWithLinkAsync(token, "password1234", "password1234")).Problem);
        Assert.Equal(PasswordProblem.SameAsEmail, (await _svc.SetPasswordWithLinkAsync(token, email, email)).Problem);
        Assert.Equal(SetPasswordStatus.Mismatch, (await _svc.SetPasswordWithLinkAsync(token, NewPassword(), NewPassword())).Status);
        Assert.NotNull(await _svc.PeekLinkAsync(token));

        var good = NewPassword();
        Assert.Equal(SetPasswordStatus.Set, (await _svc.SetPasswordWithLinkAsync(token, good, good)).Status);
    }

    [Fact]
    public async Task Garbage_and_unknown_tokens_are_not_links()
    {
        Assert.Null(await _svc.PeekLinkAsync(null));
        Assert.Null(await _svc.PeekLinkAsync(""));
        Assert.Null(await _svc.PeekLinkAsync("short"));
        Assert.Null(await _svc.PeekLinkAsync(new string('A', 43)));
        Assert.Null(await _svc.PeekLinkAsync("' OR 1=1 --" + new string('A', 32)));
    }

    [Fact]
    public async Task A_banned_account_cannot_use_its_link()
    {
        await DefaultsAsync();
        var created = await _svc.CreateAccountAsync("Banned", NewEmail(), null);
        await _accounts.SetBannedAsync(created.UserId!.Value, true);
        Assert.Null(await _svc.PeekLinkAsync(created.Link!.Token));
    }

    // ---------------------------------------------------------- sign in --
    [Fact]
    public async Task Sign_in_tells_wrong_unknown_and_right_apart_internally()
    {
        await DefaultsAsync();
        var (id, email, password) = await AccountWithPasswordAsync(_svc);
        Assert.Equal(PasswordSignInStatus.WrongPassword, (await _svc.SignInAsync(email, NewPassword())).Status);
        Assert.Equal(PasswordSignInStatus.Unknown, (await _svc.SignInAsync(NewEmail(), password)).Status);
        Assert.Equal(PasswordSignInStatus.Unknown, (await _svc.SignInAsync("nonsense", password)).Status);
        Assert.Equal(PasswordSignInStatus.Unknown, (await _svc.SignInAsync(email, null)).Status);
        Assert.Equal(PasswordSignInStatus.Unknown, (await _svc.SignInAsync(email, new string('p', 5000))).Status);
        Assert.Equal(id, (await _svc.SignInAsync(email, password)).User!.Id);
    }

    [Fact]
    public async Task A_banned_account_is_only_reported_banned_once_the_password_is_right()
    {
        await DefaultsAsync();
        var (id, email, password) = await AccountWithPasswordAsync(_svc);
        await _accounts.SetBannedAsync(id, true);
        Assert.Equal(PasswordSignInStatus.WrongPassword, (await _svc.SignInAsync(email, NewPassword())).Status);
        Assert.Equal(PasswordSignInStatus.Banned, (await _svc.SignInAsync(email, password)).Status);
    }

    [Fact]
    public async Task The_account_locks_after_the_configured_wrong_passwords_and_unlocks_when_the_time_passes()
    {
        await _settings.SaveAsync(new SiteSettings { PasswordLockoutAttempts = 3, PasswordLockoutMinutes = 10 });
        var (id, email, password) = await AccountWithPasswordAsync(_svc);

        await _svc.SignInAsync(email, NewPassword());
        await _svc.SignInAsync(email, NewPassword());
        Assert.False(await _svc.IsLockedAsync(id));
        await _svc.SignInAsync(email, NewPassword());
        Assert.True(await _svc.IsLockedAsync(id));

        // Locked: even the right password is refused, and the answer is not "wrong password".
        Assert.Equal(PasswordSignInStatus.Locked, (await _svc.SignInAsync(email, password)).Status);

        _clock.Advance(TimeSpan.FromMinutes(9.5));
        Assert.Equal(PasswordSignInStatus.Locked, (await _svc.SignInAsync(email, password)).Status);
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(await _svc.IsLockedAsync(id));
        Assert.Equal(PasswordSignInStatus.Success, (await _svc.SignInAsync(email, password)).Status);

        // The count started over: two more wrong passwords do not lock it.
        await _svc.SignInAsync(email, NewPassword());
        await _svc.SignInAsync(email, NewPassword());
        Assert.False(await _svc.IsLockedAsync(id));
        await DefaultsAsync();
    }

    [Fact]
    public async Task Wrong_passwords_outside_the_window_do_not_add_up_and_a_success_clears_the_count()
    {
        await _settings.SaveAsync(new SiteSettings { PasswordLockoutAttempts = 3, PasswordLockoutMinutes = 10 });
        var (id, email, password) = await AccountWithPasswordAsync(_svc);

        await _svc.SignInAsync(email, NewPassword());
        await _svc.SignInAsync(email, NewPassword());
        _clock.Advance(TimeSpan.FromMinutes(11)); // the window closed
        await _svc.SignInAsync(email, NewPassword());
        Assert.False(await _svc.IsLockedAsync(id));

        await _svc.SignInAsync(email, NewPassword());
        Assert.Equal(PasswordSignInStatus.Success, (await _svc.SignInAsync(email, password)).Status); // success resets
        await _svc.SignInAsync(email, NewPassword());
        await _svc.SignInAsync(email, NewPassword());
        Assert.False(await _svc.IsLockedAsync(id));
        await DefaultsAsync();
    }

    [Fact]
    public async Task Simultaneous_wrong_passwords_still_lock_at_the_limit()
    {
        await _settings.SaveAsync(new SiteSettings { PasswordLockoutAttempts = 5 });
        var (id, email, _) = await AccountWithPasswordAsync(_svc);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _svc.SignInAsync(email, NewPassword()))));
        Assert.True(await _svc.IsLockedAsync(id));
        await DefaultsAsync();
    }

    [Fact]
    public async Task Setting_a_password_through_a_new_link_clears_a_lock()
    {
        await _settings.SaveAsync(new SiteSettings { PasswordLockoutAttempts = 3 });
        var (id, email, _) = await AccountWithPasswordAsync(_svc);
        for (var i = 0; i < 3; i++)
            await _svc.SignInAsync(email, NewPassword());
        Assert.True(await _svc.IsLockedAsync(id));

        var link = await _svc.IssueLinkAsync(id, null);
        var fresh = NewPassword();
        Assert.Equal(SetPasswordStatus.Set, (await _svc.SetPasswordWithLinkAsync(link!.Token, fresh, fresh)).Status);
        Assert.False(await _svc.IsLockedAsync(id));
        Assert.Equal(PasswordSignInStatus.Success, (await _svc.SignInAsync(email, fresh)).Status);
        await DefaultsAsync();
    }

    [Fact]
    public async Task A_hash_with_fewer_rounds_is_upgraded_at_the_next_sign_in()
    {
        await DefaultsAsync();
        var (id, email, password) = await AccountWithPasswordAsync(_svc);
        var weaker = new PasswordHasher<object>(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions { IterationCount = 10_000 }));
        var old = weaker.HashPassword(null!, password);
        await _db.ExecuteAsync("UPDATE user_passwords SET password_hash = @old WHERE user_id = @id", new { old, id });

        Assert.Equal(PasswordSignInStatus.Success, (await _svc.SignInAsync(email, password)).Status);
        var now = await _db.QuerySingleOrDefaultAsync<string>("SELECT password_hash FROM user_passwords WHERE user_id = @id", new { id });
        Assert.NotEqual(old, now);
        Assert.True(PasswordAccountService.Verify(now!, password, out var rehash));
        Assert.False(rehash);
    }

    // ------------------------------------------ change, remove, stamps --
    [Fact]
    public async Task Change_needs_the_current_password_counts_wrong_ones_and_rotates_the_stamp()
    {
        await _settings.SaveAsync(new SiteSettings { PasswordLockoutAttempts = 3 });
        var (id, email, password) = await AccountWithPasswordAsync(_svc);
        var before = (await _accounts.GetAsync(id))!.SecurityStamp;
        var next = NewPassword();

        Assert.Equal(ChangePasswordStatus.WrongCurrent, await _svc.ChangePasswordAsync(id, NewPassword(), next));
        Assert.Equal(ChangePasswordStatus.Weak, await _svc.ChangePasswordAsync(id, password, "short"));
        Assert.Equal(before, (await _accounts.GetAsync(id))!.SecurityStamp);

        Assert.Equal(ChangePasswordStatus.Changed, await _svc.ChangePasswordAsync(id, password, next));
        Assert.NotEqual(before, (await _accounts.GetAsync(id))!.SecurityStamp);
        Assert.Equal(PasswordSignInStatus.WrongPassword, (await _svc.SignInAsync(email, password)).Status);
        Assert.Equal(PasswordSignInStatus.Success, (await _svc.SignInAsync(email, next)).Status);

        // Wrong current passwords count toward the lock like sign-in does.
        for (var i = 0; i < 3; i++)
            await _svc.ChangePasswordAsync(id, NewPassword(), NewPassword());
        Assert.Equal(ChangePasswordStatus.Locked, await _svc.ChangePasswordAsync(id, next, NewPassword()));
        await DefaultsAsync();
    }

    [Fact]
    public async Task The_password_cannot_be_removed_when_it_is_the_only_way_in_but_can_when_a_provider_is_linked()
    {
        await DefaultsAsync();
        var (id, email, _) = await AccountWithPasswordAsync(_svc);
        Assert.Equal(RemovePasswordStatus.LastSignInMethod, await _svc.RemovePasswordAsync(id));
        Assert.NotNull(await _svc.GetStatusAsync(id));

        await _accounts.LinkAsync(id, new ExternalIdentity("Google", "link-" + Guid.NewGuid().ToString("N"), "Linked", null, false, null));
        var before = (await _accounts.GetAsync(id))!.SecurityStamp;
        Assert.Equal(RemovePasswordStatus.Removed, await _svc.RemovePasswordAsync(id));
        Assert.Null(await _svc.GetStatusAsync(id));
        Assert.NotEqual(before, (await _accounts.GetAsync(id))!.SecurityStamp);
        Assert.Equal(PasswordSignInStatus.Unknown, (await _svc.SignInAsync(email, NewPassword())).Status);
        Assert.Equal(RemovePasswordStatus.NotSet, await _svc.RemovePasswordAsync(id));
        Assert.Equal(0, await _db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM password_links WHERE user_id = @id", new { id }));
    }

    [Fact]
    public async Task A_set_password_counts_as_a_way_in_so_the_last_provider_can_be_unlinked()
    {
        await DefaultsAsync();
        var providerId = await GoogleUserAsync(_site, "g-" + Guid.NewGuid().ToString("N"));
        Assert.False(await _accounts.UnlinkAsync(providerId, "Google")); // only way in

        var added = await _svc.AddEmailSignInAsync(providerId, NewEmail(), null);
        Assert.Equal(CreateAccountStatus.Created, added.Status);
        Assert.False(await _accounts.UnlinkAsync(providerId, "Google")); // the email sign-in has no password yet: still the only way in
        var p = NewPassword();
        await _svc.SetPasswordWithLinkAsync(added.Link!.Token, p, p);
        // With password sign-in switched off the password cannot be used, so it is not a way in: the last provider stays.
        Assert.False(await _accounts.UnlinkAsync(providerId, "Google", passwordCounts: false));
        Assert.True(await _accounts.UnlinkAsync(providerId, "Google", passwordCounts: true));
        Assert.Equal(RemovePasswordStatus.LastSignInMethod, await _svc.RemovePasswordAsync(providerId));
    }

    [Fact]
    public async Task Adding_an_email_sign_in_to_an_existing_account_checks_the_account_and_the_email()
    {
        await DefaultsAsync();
        var google = await GoogleUserAsync(_site, "g-" + Guid.NewGuid().ToString("N"));
        var (_, takenEmail, _) = await AccountWithPasswordAsync(_svc);

        Assert.Equal(CreateAccountStatus.NoSuchAccount, (await _svc.AddEmailSignInAsync(long.MaxValue, NewEmail(), null)).Status);
        Assert.Equal(CreateAccountStatus.InvalidEmail, (await _svc.AddEmailSignInAsync(google, "nope", null)).Status);
        Assert.Equal(CreateAccountStatus.EmailTaken, (await _svc.AddEmailSignInAsync(google, takenEmail, null)).Status);
        Assert.Equal(CreateAccountStatus.Created, (await _svc.AddEmailSignInAsync(google, NewEmail(), null)).Status);
        Assert.Equal(CreateAccountStatus.AlreadyHasEmailSignIn, (await _svc.AddEmailSignInAsync(google, NewEmail(), null)).Status);
        var status = await _svc.GetStatusAsync(google);
        Assert.False(status!.HasPassword);
        Assert.NotNull(status.LinkExpiresUtc);
    }

    // ----------------------------------------------------------- sign up --
    [Fact]
    public async Task Sign_up_makes_an_account_that_signs_in_and_refuses_taken_and_verified_emails()
    {
        await DefaultsAsync();
        var email = NewEmail();
        var password = NewPassword();
        var made = await _svc.SignUpAsync(null, email, password);
        Assert.Equal(SignUpStatus.Created, made.Status);
        Assert.Equal(EmailAddress.LocalPart(email), made.User!.DisplayName);
        Assert.False(made.User.EmailVerified);
        Assert.Equal(PasswordSignInStatus.Success, (await _svc.SignInAsync(email, password)).Status);

        Assert.Equal(SignUpStatus.EmailTaken, (await _svc.SignUpAsync("Other", email.ToUpperInvariant(), NewPassword())).Status);
        Assert.Equal(SignUpStatus.InvalidEmail, (await _svc.SignUpAsync("Other", "bad", NewPassword())).Status);
        Assert.Equal(SignUpStatus.Weak, (await _svc.SignUpAsync("Other", NewEmail(), "short")).Status);

        // An address another account proved through a provider is theirs: accounts are never joined by email.
        var proven = NewEmail();
        await _accounts.SignInExternalAsync(new ExternalIdentity("Google", "v-" + Guid.NewGuid().ToString("N"), "Proven", proven, true, null));
        Assert.Equal(SignUpStatus.EmailTaken, (await _svc.SignUpAsync("Squatter", proven, NewPassword())).Status);
    }

    [Fact]
    public async Task Deleting_the_account_deletes_its_credential_and_links()
    {
        await DefaultsAsync();
        var (id, _, _) = await AccountWithPasswordAsync(_svc);
        await _svc.IssueLinkAsync(id, null);
        await _accounts.DeleteAsync(id);
        Assert.Equal(0, await _db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_passwords WHERE user_id = @id", new { id }));
        Assert.Equal(0, await _db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM password_links WHERE user_id = @id", new { id }));
    }

    [Fact]
    public async Task Users_only_reachable_through_a_provider_ignore_password_holders()
    {
        await DefaultsAsync();
        var store = _site.Services.GetRequiredService<AuthProviderStore>();
        var withPassword = await GoogleUserAsync(_site, "p-" + Guid.NewGuid().ToString("N"));
        var plain = await GoogleUserAsync(_site, "q-" + Guid.NewGuid().ToString("N"));
        var before = await store.CountUsersOnlyReachableThroughAsync("Google");
        var added = await _svc.AddEmailSignInAsync(withPassword, NewEmail(), null);
        var p = NewPassword();
        await _svc.SetPasswordWithLinkAsync(added.Link!.Token, p, p);
        Assert.Equal(before - 1, await store.CountUsersOnlyReachableThroughAsync("Google"));
        Assert.NotEqual(withPassword, plain);
    }
}
