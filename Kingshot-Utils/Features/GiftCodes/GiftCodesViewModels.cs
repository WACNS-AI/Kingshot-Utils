using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>One code on the public list. <see cref="IsNew"/>: published within the owner's "new" window. <see cref="FoundUtc"/>: when it was published (first seen when it has no publish time).</summary>
public sealed record GiftCodeCard(string Code, DateTime? ExpiresUtc, bool IsNew, DateTime FoundUtc);

/// <param name="Codes">The active codes, one page.</param>
/// <param name="Summary">The hero numbers: how many are active and when the first expires.</param>
/// <param name="Past">Ended and expired codes, one page; null when the fold is closed and not loaded, or ShowPast is off.</param>
/// <param name="ShowPast">The past fold exists at all (the owner's setting).</param>
/// <param name="PastOpen">The visitor asked for the fold open (<c>?open=past</c> or <c>?past</c>).</param>
/// <param name="PastTotal">How many past codes there are; only known when <paramref name="Past"/> was loaded.</param>
/// <param name="Intro">The owner's text above the list, or null for the built-in line.</param>
/// <param name="AutoRedeem">Whether the visitor may use auto-redeem (the page links to it).</param>
public sealed record GiftCodesPageVm(
    Paged<GiftCodeCard> Codes,
    ActiveSummary Summary,
    Paged<GiftCodeCard>? Past,
    bool ShowPast,
    bool PastOpen,
    long? PastTotal,
    string RedeemPageUrl,
    string? Intro,
    bool AutoRedeem,
    DataStatusVm Freshness
);

/// <summary>One active code on a player's status page, with that player's result. Status: none, or a redemption status.</summary>
public sealed record GiftCodeMeRow(long CodeId, string Code, DateTime? ExpiresUtc, string Status, string? Message);

/// <param name="Player">The registration for <see cref="GovernorId"/>, or null when the ID is not registered.</param>
/// <param name="Notice">Whitelisted outcome code of the last action (<c>GiftCodes.Me.Notice.{code}</c>).</param>
public sealed record GiftCodeMeVm(
    string? GovernorId,
    GiftCodePlayer? Player,
    Paged<GiftCodeMeRow> Codes,
    Kingshot_Utils.Security.RecaptchaWidget? Recaptcha,
    string? Notice,
    bool InputInvalid,
    bool RunsPaused,
    string RedeemPageUrl
)
{
    /// <summary>What <c>giftcodes.redeem-now</c> and <c>giftcodes.claim-all</c> say about this visitor and player (null for the owner looking at someone else's).</summary>
    public Kingshot_Utils.Features.Eligibility.EligibilityDecision? RedeemNow { get; init; }

    public Kingshot_Utils.Features.Eligibility.EligibilityDecision? ClaimAll { get; init; }

    /// <summary>Signed in without a linked governor ID: the page asks them to link one first.</summary>
    public bool NeedsLink { get; init; }

    /// <summary>The page is the visitor's own player (false: the owner looking at someone else's, from admin).</summary>
    public bool Own { get; init; } = true;

    /// <summary>Active codes this player has claimed (success or already redeemed), out of all active codes.</summary>
    public long Claimed { get; init; }

    /// <summary>All active codes, claimed or not: the denominator of the progress line.</summary>
    public long TotalActive { get; init; }

    /// <summary>The "Redeem now" run being followed, while it is queued or running (the page shows its progress); null otherwise.</summary>
    public ClaimRun? Run { get; init; }

    /// <summary>Seconds between status polls while <see cref="Run"/> is active.</summary>
    public int PollSeconds { get; init; }

    /// <summary>The ID can be registered, or turned back on after registering moved behind sign-in.</summary>
    public bool CanRegister => Own && GovernorId is not null && (Player is null || Player.PausedReason == GiftRedeemService.PlayerPausedReregister);
}
