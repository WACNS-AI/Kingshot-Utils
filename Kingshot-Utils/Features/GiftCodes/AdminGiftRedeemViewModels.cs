using Kingshot_Utils.Features.GiftCodes.Controllers;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>The auto-redeem settings as typed. Tag lists are comma or space separated; a blank secret keeps the stored one.</summary>
public sealed class GiftRedeemSettingsForm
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

    public bool UseDirect { get; set; }
    public string? ProxyCheckUrl { get; set; }
    public int? ProxyCheckSeconds { get; set; }
    public int? ProxyCheckParallel { get; set; }
    public int? ProxyMax { get; set; }
    public int? ProxySourceSeconds { get; set; }
    public bool RecaptchaEnabled { get; set; }
    public string? RecaptchaKind { get; set; }
    public string? RecaptchaSiteKey { get; set; }
    public string? RecaptchaSecret { get; set; }
    public double? RecaptchaMinScore { get; set; }

    public static GiftRedeemSettingsForm From(SiteSettings s) =>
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
            UseDirect = s.GiftRedeemUseDirect,
            ProxyCheckUrl = s.GiftRedeemProxyCheckUrl,
            ProxyCheckSeconds = s.GiftRedeemProxyCheckSeconds,
            ProxyCheckParallel = s.GiftRedeemProxyCheckParallel,
            ProxyMax = s.GiftRedeemProxyMax,
            ProxySourceSeconds = s.GiftRedeemProxySourceSeconds,
            RecaptchaEnabled = s.RecaptchaEnabled,
            RecaptchaKind = s.RecaptchaKind.ToString(),
            RecaptchaSiteKey = s.RecaptchaSiteKey,
            RecaptchaMinScore = s.RecaptchaMinScore,
        };
}

public sealed record AdminGiftRedeemPageModel(
    GiftRedeemSettingsForm Form,
    SiteSettings Settings,
    RedeemState State,
    bool Paused,
    IReadOnlyList<CodeProgress> Progress,
    long PendingWork,
    long Players,
    long PausedPlayers,
    IReadOnlyList<GiftCodePlayer> Recent,
    bool HasRecaptchaSecret,
    IReadOnlyList<string> Errors,
    string? Done,
    string? DoneDetail,
    string? DoneDetail2 = null,
    string? DoneDetail3 = null,
    IReadOnlyList<ExitStatus>? Exits = null,
    IReadOnlyList<GiftProxyEntry>? Proxies = null,
    ProxyTaskStatus? ProxyTask = null,
    PlayerListFilter? PlayerFilter = null,
    long PlayerMatches = 0,
    ProxyListFilter? ProxyFilter = null,
    IReadOnlyList<GiftProxyEntry>? ProxiesShown = null,
    int CallsPerMinute = 1,
    KeysetPage<GiftCodePlayer>? PlayerPage = null,
    Paged<GiftProxyEntry>? ProxyPage = null
)
{
    public PlayerListFilter PlayerList => PlayerFilter ?? PlayerListFilter.None;
    public ProxyListFilter ProxyList => ProxyFilter ?? ProxyListFilter.None;

    /// <summary>The newer/older links of the filtered registered-ID list; it opens at the fragment of its own fold.</summary>
    public PagerVm PlayerPager =>
        PlayerPage is null ? new PagerVm(1, 1, 0) : PagerVm.ForKeyset(PlayerPage, "players");
}

public sealed record CodeClaimsPageModel(CodeProgress Progress, string Status, KeysetPage<CodeClaimPlayer> Page)
{
    public IReadOnlyList<CodeClaimPlayer> Players => Page.Items;
    public long Count => Status == "success" ? Progress.Success : Progress.Already;
}
