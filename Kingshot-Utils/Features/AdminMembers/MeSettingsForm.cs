using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminMembers;

/// <summary>The Me and verification settings as typed on Admin → Users. Unchecked switches and boxes post nothing, so they bind to false and empty.</summary>
public sealed class MeSettingsForm
{
    public int? MeOfficerMinRank { get; set; }
    public List<string> MeOfficerMethods { get; set; } = [];
    public string? MeRankMap { get; set; }
    public int? MeStaleHours { get; set; }
    public int? MeCacheSeconds { get; set; }
    public string? MeDefaultTimeZone { get; set; }
    /// <summary>Left out of an older post: the saved value stays.</summary>
    public int? SensitiveShieldMaxAgeMinutes { get; set; }
    public int? SensitiveMaxFutureDays { get; set; }
    public bool MeDeviceHintEnabled { get; set; }
    public bool MeSweepEnabled { get; set; }

    public bool IsValid =>
        MeOfficerMinRank is >= SiteSettings.MinMeOfficerRank and <= SiteSettings.MaxMeOfficerRank
        && MeStaleHours is >= SiteSettings.MinMeStaleHours and <= SiteSettings.MaxMeStaleHours
        && (SensitiveShieldMaxAgeMinutes is null or (>= SiteSettings.MinSensitiveShieldMaxAgeMinutes and <= SiteSettings.MaxSensitiveShieldMaxAgeMinutes))
        && (SensitiveMaxFutureDays is null or (>= SiteSettings.MinSensitiveMaxFutureDays and <= SiteSettings.MaxSensitiveMaxFutureDays))
        && MeCacheSeconds is >= SiteSettings.MinMeCacheSeconds and <= SiteSettings.MaxMeCacheSeconds
        && UserLocaleStore.IsValidTimeZone(MeDefaultTimeZone?.Trim())
        && MeRoles.IsValidMethods(string.Join(',', MeOfficerMethods))
        && MeRoles.IsValidRankMap(MeRankMap);

    /// <summary>Known methods only, in the canonical order, so a saved value never depends on the order the boxes were ticked.</summary>
    public string MethodsText => string.Join(',', VerificationMethods.All.Where(m => MeOfficerMethods.Contains(m, StringComparer.OrdinalIgnoreCase)));
}
