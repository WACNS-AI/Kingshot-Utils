using Kingshot_Utils.Features.GiftCodes.Controllers;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>The notices every redeem page shows: the code of what just happened (and its numbers) and the codes of what went wrong.</summary>
public sealed record RedeemNotices(
    IReadOnlyList<string> Errors,
    string? Done,
    string? Detail = null,
    string? Detail2 = null,
    string? Detail3 = null
)
{
    public static readonly RedeemNotices None = new([], null);
}

/// <summary>The four pages of the redeem area, for the tab row.</summary>
public enum RedeemTab
{
    Queue,
    Proxies,
    Exits,
    Limits,
}

/// <summary>
/// The Limits page's settings as typed: what the redeemer may do (rate, retries, pauses, sync, who may register, reCAPTCHA, the
/// service address and key). A field the form does not carry keeps the stored value; the proxy fields are not here, so saving this
/// page can never change them. Tag lists are comma or space separated; a blank secret keeps the stored one.
/// </summary>
public sealed class RedeemLimitsForm
{
    public bool Enabled { get; set; }
    public int? PerMinute { get; set; }
    public int? MaxRetries { get; set; }
    public int? RetryDelayMinutes { get; set; }
    public int? ParallelCalls { get; set; }
    public int? ProxyMaxRestMinutes { get; set; }
    public int? PauseAfterInvalid { get; set; }
    public string? WhoMayRegister { get; set; }
    public string? AllianceTags { get; set; }
    public int? SyncHours { get; set; }

    /// <summary>Null when the form does not carry the field (an older page): the stored choice stays.</summary>
    public bool? RosterSyncPaused { get; set; }

    public string? SyncLeavers { get; set; }
    public string? Endpoint { get; set; }
    public string? SigningKey { get; set; }
    public bool RecaptchaEnabled { get; set; }
    public string? RecaptchaKind { get; set; }
    public string? RecaptchaSiteKey { get; set; }
    public string? RecaptchaSecret { get; set; }
    public double? RecaptchaMinScore { get; set; }

    public static RedeemLimitsForm From(SiteSettings s) =>
        new()
        {
            Enabled = s.GiftRedeemEnabled,
            PerMinute = s.GiftRedeemPerMinute,
            MaxRetries = s.GiftRedeemMaxRetries,
            RetryDelayMinutes = s.GiftRedeemRetryDelayMinutes,
            ParallelCalls = s.GiftRedeemParallelCalls,
            ProxyMaxRestMinutes = s.GiftRedeemProxyMaxRestMinutes,
            PauseAfterInvalid = s.GiftRedeemPauseAfterInvalid,
            WhoMayRegister = s.GiftRedeemWhoMayRegister.ToString(),
            AllianceTags = string.Join(", ", s.GiftRedeemAllianceTags),
            SyncHours = s.GiftRedeemSyncHours,
            RosterSyncPaused = s.RosterSyncPaused,
            SyncLeavers = s.GiftRedeemSyncLeavers.ToString(),
            Endpoint = s.GiftRedeemEndpoint,
            SigningKey = s.GiftRedeemSigningKey,
            RecaptchaEnabled = s.RecaptchaEnabled,
            RecaptchaKind = s.RecaptchaKind.ToString(),
            RecaptchaSiteKey = s.RecaptchaSiteKey,
            RecaptchaMinScore = s.RecaptchaMinScore,
        };
}

/// <summary>The Proxies page's settings as typed: how proxies are checked and how many are kept. A field left out keeps the stored value.</summary>
public sealed class RedeemProxySettingsForm
{
    public string? ProxyCheckUrl { get; set; }
    public int? ProxyCheckSeconds { get; set; }
    public int? ProxyCheckParallel { get; set; }
    public int? ProxyMax { get; set; }
    public int? ProxySourceSeconds { get; set; }

    public static RedeemProxySettingsForm From(SiteSettings s) =>
        new()
        {
            ProxyCheckUrl = s.GiftRedeemProxyCheckUrl,
            ProxyCheckSeconds = s.GiftRedeemProxyCheckSeconds,
            ProxyCheckParallel = s.GiftRedeemProxyCheckParallel,
            ProxyMax = s.GiftRedeemProxyMax,
            ProxySourceSeconds = s.GiftRedeemProxySourceSeconds,
        };
}

/// <summary>The Queue page: run state, progress per code, adding players, rosters and the registered IDs.</summary>
public sealed record AdminGiftRedeemPageModel(
    SiteSettings Settings,
    RedeemState State,
    bool Paused,
    IReadOnlyList<CodeProgress> Progress,
    long PendingWork,
    long Players,
    long PausedPlayers,
    IReadOnlyList<GiftCodePlayer> Recent,
    RedeemNotices Notices,
    PlayerListFilter PlayerFilter,
    long PlayerMatches,
    int CallsPerMinute,
    KeysetPage<GiftCodePlayer> PlayerPage
)
{
    /// <summary>The newer/older links of the filtered registered-ID list; it opens at the fragment of its own fold.</summary>
    public PagerVm PlayerPager => PagerVm.ForKeyset(PlayerPage, "players");
}

/// <summary>The Proxies page: the stored list (filtered and paged), the background run, adding proxies and the proxy settings.</summary>
public sealed record RedeemProxiesPageModel(
    SiteSettings Settings,
    RedeemProxySettingsForm Form,
    IReadOnlyList<GiftProxyEntry> Proxies,
    IReadOnlyList<GiftProxyEntry> ProxiesShown,
    Paged<GiftProxyEntry> ProxyPage,
    ProxyListFilter Filter,
    ProxyTaskStatus? Task,
    RedeemNotices Notices
);

/// <summary>The Exits page: how each connection (the server's own and every proxy) is doing.</summary>
public sealed record RedeemExitsPageModel(SiteSettings Settings, IReadOnlyList<ExitStatus> Exits, RedeemNotices Notices);

/// <summary>The Limits page: the settings form.</summary>
public sealed record RedeemLimitsPageModel(RedeemLimitsForm Form, bool HasRecaptchaSecret, RedeemNotices Notices);

public sealed record CodeClaimsPageModel(CodeProgress Progress, string Status, KeysetPage<CodeClaimPlayer> Page)
{
    public IReadOnlyList<CodeClaimPlayer> Players => Page.Items;
    public long Count => Status == "success" ? Progress.Success : Progress.Already;
}
