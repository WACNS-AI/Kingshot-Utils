using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.GiftCodes.Sources;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>The gift-code settings as typed in admin.</summary>
public sealed class GiftCodeSettingsForm
{
    public bool CheckEnabled { get; set; }
    public int? IntervalMinutes { get; set; }
    public bool AutoPublishAll { get; set; }
    public int? NewBadgeHours { get; set; }
    public int? UnavailableRetryHours { get; set; }
    public int? FetchTimeoutSeconds { get; set; }
    public string? RedeemPageUrl { get; set; }
    public string? Intro { get; set; }
    public bool ShowPast { get; set; }
    public bool ExpiryCheckEnabled { get; set; }
    public int? ExpiryCheckHours { get; set; }
    public string? ExpiryCheckPlayer { get; set; }

    public static GiftCodeSettingsForm From(SiteSettings s) =>
        new()
        {
            CheckEnabled = s.GiftCodeCheckEnabled,
            IntervalMinutes = s.GiftCodeCheckIntervalMinutes,
            AutoPublishAll = s.GiftCodeAutoPublishAll,
            NewBadgeHours = s.GiftCodeNewBadgeHours,
            UnavailableRetryHours = s.GiftCodeUnavailableRetryHours,
            FetchTimeoutSeconds = s.GiftCodeFetchTimeoutSeconds,
            RedeemPageUrl = s.GiftCodeRedeemPageUrl,
            Intro = s.GiftCodesIntro,
            ShowPast = s.GiftCodesShowPast,
            ExpiryCheckEnabled = s.GiftCodeExpiryCheckEnabled,
            ExpiryCheckHours = s.GiftCodeExpiryCheckHours,
            ExpiryCheckPlayer = s.GiftCodeExpiryCheckPlayer,
        };
}

/// <summary>A source as typed in the "Add a source" form.</summary>
public sealed class GiftCodeSourceForm
{
    public string? Name { get; set; }
    public string? Url { get; set; }
    public string? Kind { get; set; }
    public string? StartMarker { get; set; }
    public string? EndMarker { get; set; }
    public bool Trusted { get; set; }

    /// <summary>Owner only: the site owner allowed this site to read the source although robots.txt disallows it.</summary>
    public bool RobotsPermission { get; set; }

    /// <summary>Owner only: who granted the permission, and when.</summary>
    public string? RobotsPermissionNote { get; set; }
}

public sealed record AdminGiftCodesPageModel(
    GiftCodeSettingsForm Form,
    GiftCodeSourceForm SourceForm,
    IReadOnlyList<GiftCode> Pending,
    IReadOnlyList<GiftCode> Active,
    IReadOnlyList<GiftCode> Inactive,
    IReadOnlyList<GiftCodeSource> Sources,
    IReadOnlyList<string> Kinds,
    IReadOnlyList<GiftCodeRun> Runs,
    IReadOnlyList<string> Errors,
    string? Done,
    ExpiryCheckPlayer? ExpiryPlayer = null,
    bool ViewerIsOwner = false
);
