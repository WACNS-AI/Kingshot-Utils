using System.Net;
using System.Security.Cryptography;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>Regression tests for the findings of the email + password security review.</summary>
public class PasswordSecurityTests
{
    /// <summary>A password made at run time (never a literal in the repository), long enough for the default rule.</summary>
    private static string NewPassword() => "Pw" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));

    private static string NewEmail() => $"sec-{Guid.NewGuid():N}@example.test";

    private static async Task EnablePasswordSignInAsync(SiteFactory f)
    {
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { PasswordSigninEnabled = true });
    }

    /// <summary>An owner-created account whose link has been redeemed: it signs in with the returned email and password.</summary>
    private static async Task<(long Id, string Email, string Password)> AccountWithPasswordAsync(SiteFactory f)
    {
        var passwords = f.Services.GetRequiredService<PasswordAccountService>();
        var email = NewEmail();
        var created = await passwords.CreateAccountAsync("Sec Test", email, null);
        Assert.Equal(CreateAccountStatus.Created, created.Status);
        var password = NewPassword();
        var set = await passwords.SetPasswordWithLinkAsync(created.Link!.Token, password, password);
        Assert.Equal(SetPasswordStatus.Set, set.Status);
        return (created.UserId!.Value, email, password);
    }

    private static Task<HttpResponseMessage> SignInAsync(SiteFactory f, string email, string password) =>
        new UserSession(f).PostFormAsync("/signin", "/signin/password", new() { ["email"] = email, ["password"] = password });

    [Fact]
    public async Task A_successful_sign_in_does_not_clear_the_addresss_failure_count()
    {
        using var f = new SiteFactory();
        await EnablePasswordSignInAsync(f);
        var attacker = await AccountWithPasswordAsync(f);
        var victim = await AccountWithPasswordAsync(f);

        // Four guesses against the victim, then the attacker signs in to their own account from the same address...
        for (var i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.OK, (await SignInAsync(f, victim.Email, NewPassword())).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await SignInAsync(f, attacker.Email, attacker.Password)).StatusCode);

        // ...which must not buy more guesses: the fifth failure still locks the address.
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(f, victim.Email, NewPassword())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignInAsync(f, victim.Email, NewPassword())).StatusCode);
    }

    [Fact]
    public void Ipv6_addresses_in_one_slash_64_share_a_throttle_key()
    {
        static string Key(string ip) =>
            Kingshot_Utils.Features.Accounts.Controllers.PasswordController.ThrottleKeyFor("pw-", IPAddress.Parse(ip));

        // One connection's /64: rotating the interface id must not give it a fresh counter.
        Assert.Equal(Key("2001:db8:1:2::1"), Key("2001:db8:1:2:ffff:ffff:ffff:fffe"));
        Assert.NotEqual(Key("2001:db8:1:2::1"), Key("2001:db8:1:3::1"));
        // IPv4 stays per address.
        Assert.NotEqual(Key("192.0.2.1"), Key("192.0.2.2"));
        Assert.StartsWith("pw-", Key("192.0.2.1"));
        Assert.True(Key("2001:db8::1").Length <= 45); // fits login_failures.ip
    }

    [Fact]
    public async Task Owner_paths_refuse_an_email_another_account_has_verified()
    {
        using var f = new SiteFactory();
        var accounts = f.Services.GetRequiredService<AccountService>();
        var passwords = f.Services.GetRequiredService<PasswordAccountService>();
        var email = NewEmail();
        var google = await accounts.SignInExternalAsync(new ExternalIdentity("Google", Guid.NewGuid().ToString("N"), "Google User", email, true, null));
        var holder = Assert.IsType<SignInOutcome.Created>(google).User;
        var other = Assert.IsType<SignInOutcome.Created>(
            await accounts.SignInExternalAsync(new ExternalIdentity("Discord", Guid.NewGuid().ToString("N"), "Other", null, false, null))
        ).User;

        // A new account, or another existing one, must not be handed the address someone else proved.
        Assert.Equal(CreateAccountStatus.EmailTaken, (await passwords.CreateAccountAsync("Twin", email.ToUpperInvariant(), null)).Status);
        Assert.Equal(CreateAccountStatus.EmailTaken, (await passwords.AddEmailSignInAsync(other.Id, email, null)).Status);
        Assert.Null(await passwords.GetStatusAsync(other.Id));

        // The account that proved it may still use it for email sign-in.
        Assert.Equal(CreateAccountStatus.Created, (await passwords.AddEmailSignInAsync(holder.Id, email, null)).Status);
    }

    [Fact]
    public async Task A_set_password_token_never_reaches_a_trace_span()
    {
        using var f = new SiteFactory();
        var created = await f.Services.GetRequiredService<PasswordAccountService>().CreateAccountAsync("Span", NewEmail(), null);
        var token = created.Link!.Token;
        var seen = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = s => s.Name == "Microsoft.AspNetCore",
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) =>
                System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a =>
            {
                seen.Enqueue(a.DisplayName);
                foreach (var tag in a.TagObjects)
                    seen.Enqueue($"{tag.Key}={tag.Value}");
            },
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);

        Assert.Equal(HttpStatusCode.OK, (await new UserSession(f).GetAsync($"/account/set-password/{token}")).StatusCode);

        Assert.True(await Eventually.UntilAsync(() => seen.Any(t => t.Contains("/account/set-password/***", StringComparison.Ordinal))));
        Assert.DoesNotContain(seen, t => t.Contains(token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Parallel_guesses_cannot_check_more_passwords_than_the_lockout_allows()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { PasswordLockoutAttempts = 3 });
        var account = await AccountWithPasswordAsync(f);
        var passwords = f.Services.GetRequiredService<PasswordAccountService>();

        var results = await Task.WhenAll(
            Enumerable.Range(0, 16).Select(_ => Task.Run(() => passwords.SignInAsync(account.Email, NewPassword())))
        );

        // Only as many passwords are checked as the limit allows; the rest are refused as locked without a check.
        Assert.Equal(3, results.Count(r => r.Status == PasswordSignInStatus.WrongPassword));
        Assert.Equal(13, results.Count(r => r.Status == PasswordSignInStatus.Locked));
        Assert.Equal(PasswordSignInStatus.Locked, (await passwords.SignInAsync(account.Email, account.Password)).Status);
    }

    [Fact]
    public async Task A_right_password_after_wrong_ones_clears_the_count()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { PasswordLockoutAttempts = 3 });
        var account = await AccountWithPasswordAsync(f);
        var passwords = f.Services.GetRequiredService<PasswordAccountService>();

        for (var i = 0; i < 2; i++)
            Assert.Equal(PasswordSignInStatus.WrongPassword, (await passwords.SignInAsync(account.Email, NewPassword())).Status);
        // The attempt that reaches the limit is still checked, and a right one unlocks at once.
        Assert.Equal(PasswordSignInStatus.Success, (await passwords.SignInAsync(account.Email, account.Password)).Status);
        Assert.False(await passwords.IsLockedAsync(account.Id));
        Assert.Equal(PasswordSignInStatus.WrongPassword, (await passwords.SignInAsync(account.Email, NewPassword())).Status);

        // Changing the password with the right current one clears the count too.
        Assert.Equal(ChangePasswordStatus.Changed, await passwords.ChangePasswordAsync(account.Id, account.Password, NewPassword()));
        Assert.False(await passwords.IsLockedAsync(account.Id));
    }
}
