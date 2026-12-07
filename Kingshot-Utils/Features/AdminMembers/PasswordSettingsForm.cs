using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminMembers;

/// <summary>The "Email sign-in" settings as typed on Admin → Users. Unchecked switches post nothing, so they bind to false.</summary>
public sealed class PasswordSettingsForm
{
    public bool PasswordSigninEnabled { get; set; }
    public bool PasswordSignupEnabled { get; set; }
    public int? PasswordMinLength { get; set; }
    public int? PasswordLockoutAttempts { get; set; }
    public int? PasswordLockoutMinutes { get; set; }
    public int? SetPasswordLinkHours { get; set; }

    public bool IsValid =>
        PasswordMinLength is >= SiteSettings.MinPasswordMinLength and <= SiteSettings.MaxPasswordMinLength
        && PasswordLockoutAttempts is >= SiteSettings.MinPasswordLockoutAttempts and <= SiteSettings.MaxPasswordLockoutAttempts
        && PasswordLockoutMinutes is >= SiteSettings.MinPasswordLockoutMinutes and <= SiteSettings.MaxPasswordLockoutMinutes
        && SetPasswordLinkHours is >= SiteSettings.MinSetPasswordLinkHours and <= SiteSettings.MaxSetPasswordLinkHours;
}

/// <summary>The one page that shows a new set-password link. The link is in <see cref="Url"/> and nowhere else.</summary>
public sealed record PasswordLinkModel(string DisplayName, string Email, string Url, DateTime ExpiresUtc, bool Created);
