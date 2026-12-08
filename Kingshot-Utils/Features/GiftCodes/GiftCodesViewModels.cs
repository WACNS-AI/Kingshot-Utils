using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>One code on the public list. <see cref="IsNew"/>: published within the owner's "new" window. <see cref="FoundUtc"/>: when it was published (first seen when it has no publish time).</summary>
public sealed record GiftCodeCard(string Code, DateTime? ExpiresUtc, bool IsNew, DateTime FoundUtc);

/// <param name="Codes">The active codes, one page, with the visitor's status when they have a player.</param>
/// <param name="Summary">The hero numbers: how many are active and when the first expires.</param>
/// <param name="Past">Ended and expired codes, one page; null when the fold is closed and not loaded, or ShowPast is off.</param>
/// <param name="ShowPast">The past fold exists at all (the owner's setting).</param>
/// <param name="PastOpen">The visitor asked for the fold open (<c>?open=past</c> or <c>?past</c>).</param>
/// <param name="PastTotal">How many past codes there are; only known when <paramref name="Past"/> was loaded.</param>
/// <param name="Intro">The owner's text above the list, or null for the built-in line.</param>
/// <param name="AutoRedeem">Whether the visitor may use auto-redeem (My panel shows).</param>
public sealed record GiftCodesPageVm(
    Paged<GiftCodeRowVm> Codes,
    ActiveSummary Summary,
    Paged<GiftCodeCard>? Past,
    bool ShowPast,
    bool PastOpen,
    long? PastTotal,
    string RedeemPageUrl,
    string? Intro,
    bool AutoRedeem,
    DataStatusVm Freshness
)
{
    /// <summary>My panel; null when the visitor may not use auto-redeem at all (the feature is hidden for them).</summary>
    public GiftPanelVm? Panel { get; init; }

    /// <summary>Whitelisted outcome code of the last action (<c>GiftCodes.Me.Notice.{code}</c>).</summary>
    public string? Notice { get; init; }

    /// <summary>The followed one-code run, while it is queued or running.</summary>
    public Kingshot_Utils.Features.GiftCodes.Runs.ClaimRun? FollowedRun { get; init; }

    public int PollSeconds { get; init; }

    public bool RunsPaused { get; init; }

    public Kingshot_Utils.Security.RecaptchaWidget? Recaptcha { get; init; }

    /// <summary>The visitor's status could not be read: the public list is still shown.</summary>
    public bool StatusFailed { get; init; }

    /// <summary>The owner is looking at someone else's player (no claim, no register; redeem and remove act on that ID).</summary>
    public bool OwnerView { get; init; }

    /// <summary>"Claimed for you"; null unless the visitor is signed in with a registered player and the panel is on.</summary>
    public GiftReceiptsVm? Receipts { get; init; }
}

/// <summary>One line of "Claimed for you". <see cref="NeedsPlayer"/>: the queue could not finish it (shown as "Needs you" with the official link). <see cref="IsNew"/>: newer than the visitor's last look.</summary>
public sealed record GiftReceiptVm(string Code, DateTime AtUtc, bool NeedsPlayer, bool IsNew);

public sealed record GiftReceiptsVm(IReadOnlyList<GiftReceiptVm> Items)
{
    public int NewCount => Items.Count(i => i.IsNew);
}

/// <summary>The "My panel" state of the visitor (the card on /gift-codes and the Home gift card).</summary>
public enum GiftPanelState
{
    /// <summary>Not signed in: "Sign in to see which codes you have claimed."</summary>
    SignedOut,

    /// <summary>Signed in with no player linked.</summary>
    NoPlayer,

    /// <summary>A player is linked but not registered for auto-redeem.</summary>
    NotRegistered,

    /// <summary>Registered and running.</summary>
    Registered,

    /// <summary>Registered, and the player is paused (the site paused it, or it needs registering again).</summary>
    Paused,
}

/// <summary>The newest code on the list, for a card.</summary>
public sealed record GiftCodeHead(string Code, DateTime? ExpiresUtc, DateTime? PublishedUtc);

/// <summary>A claim run as the card shows it: still going (progress), or just ended (its result).</summary>
public sealed record ClaimRunVm(long Id, string Status, bool Active, int Done, int Total, ClaimAllResult? Result);

/// <summary>What the caller of <see cref="IGiftCardBuilder"/> decides: where Claim all posts, which reason lines it words differently, where a sign-in returns.</summary>
public sealed record GiftCardOptions(
    string FormAction,
    IReadOnlyDictionary<Kingshot_Utils.Features.Eligibility.EligibilityReason, string>? ReasonOverrides = null,
    string ReturnUrl = "/gift-codes"
);

/// <summary>
/// The answer to "how do my codes stand": one value for /gift-codes (My panel) and for Home (S9). <see cref="ClaimAll"/> already holds
/// the allowed state and the reasons; <see cref="Run"/> is the visitor's active run or one that ended recently.
/// </summary>
public sealed record GiftCardVm(
    GiftPanelState State,
    string? GovernorId,
    string? Name,
    int Active,
    int Claimed,
    GiftCodeHead? Newest,
    DateTimeOffset? SoonestUnclaimedExpiryUtc,
    Kingshot_Utils.Components.ActionVm ClaimAll,
    ClaimRunVm? Run
)
{
    /// <summary>Codes "Claim all" would try now (active, not settled for this player), capped by the builder.</summary>
    public int ToClaim { get; init; }

    /// <summary>The most codes one claim takes (owner's <c>HomeClaimMaxCodes</c>).</summary>
    public int MaxPerRun { get; init; }

    /// <summary>The player's pause reason key (<c>GiftCodes.Me.Paused.{reason}</c>) while <see cref="State"/> is <see cref="GiftPanelState.Paused"/>.</summary>
    public string? PausedReason { get; init; }
}

/// <summary>How close a code is to its end, from the owner's two thresholds.</summary>
public enum ExpiryTone
{
    None,
    Normal,
    Soon,
    Urgent,
    Expired,
}

/// <summary>One active code on the list, with the facts the row shows. <see cref="Status"/> is null when the visitor has no player in the panel.</summary>
public sealed record GiftCodeRowVm(
    long Id,
    string Code,
    DateTime? ExpiresUtc,
    DateTime FoundUtc,
    bool IsNew,
    string? Status,
    ExpiryTone Tone,
    DateTime? CheckedUtc,
    long? ClaimedBy,
    Kingshot_Utils.Components.ActionVm? Redeem
)
{
    public bool Claimed => Status is "success" or "already";
}

/// <summary>My panel on /gift-codes: the card plus what only this page shows (register form, copy texts, the remove question).</summary>
public sealed record GiftPanelVm(
    GiftCardVm Card,
    bool Own,
    GiftCodePlayer? Player,
    Kingshot_Utils.Components.ActionVm? Register,
    bool CanRegister,
    string CopyAll,
    int CopyAllCount,
    string CopyUnclaimed,
    int CopyUnclaimedCount,
    string RedeemPageUrl
);

/// <summary>What the page needs to know about the visitor's request (the controller reads the query string).</summary>
public sealed record GiftPageRequest(Kingshot_Utils.Features.Me.MeContext Me, int? Page, string? GovernorId, bool OwnerView, string? Notice, int? PastPage = null, string? Open = null, ClaimRunVm? OwnerRun = null)
{
    public bool Own => !OwnerView;
}
