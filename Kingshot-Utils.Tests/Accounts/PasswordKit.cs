using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>Shared set-up for the email sign-in tests. Passwords and emails are made fresh each call: no literal secrets in the tests.</summary>
internal static partial class PasswordKit
{
    /// <summary>A password that passes the default rule and is on no list (made fresh each call).</summary>
    public static string NewPassword() => "Pw-" + Guid.NewGuid().ToString("N");

    public static string NewEmail() => $"user-{Guid.NewGuid():N}@example.test";

    public static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    [GeneratedRegex("/account/set-password/([A-Za-z0-9_-]{43})")]
    private static partial Regex LinkPattern();

    /// <summary>The token in a page that shows a set-password link, or null.</summary>
    public static string? TokenIn(string html) => LinkPattern().Match(html) is { Success: true } m ? m.Groups[1].Value : null;

    public static async Task SaveSettingsAsync(SiteFactory f, Func<SiteSettings, SiteSettings> change)
    {
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync(change(await settings.GetAsync()));
    }

    /// <summary>Email sign-in switched on (it is off by default).</summary>
    public static Task EnableAsync(SiteFactory f, Func<SiteSettings, SiteSettings>? more = null) =>
        SaveSettingsAsync(f, s => (more?.Invoke(s) ?? s) with { PasswordSigninEnabled = true });

    /// <summary>An account made by the owner and its password set through the link: ready to sign in with <paramref name="password"/>.</summary>
    public static async Task<(long UserId, string Email, string Password)> AccountWithPasswordAsync(PasswordAccountService svc, string? name = null)
    {
        var email = NewEmail();
        var created = await svc.CreateAccountAsync(name ?? "Test Account", email, null);
        var password = NewPassword();
        var set = await svc.SetPasswordWithLinkAsync(created.Link!.Token, password, password);
        Assert.Equal(SetPasswordStatus.Set, set.Status);
        return (created.UserId!.Value, email, password);
    }

    public static async Task<long> GoogleUserAsync(SiteFactory f, string key, string name = "Google Gina")
    {
        var outcome = await f.Services.GetRequiredService<AccountService>().SignInExternalAsync(new ExternalIdentity("Google", key, name, null, false, null));
        return ((SignInOutcome.Created)outcome).User.Id;
    }
}
