using System.Collections.Concurrent;
using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.GiftCodes;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Home;

/// <summary>Where a signed-in visitor stands for "Claim from Home".</summary>
public enum ClaimCase
{
    SignedOut,
    NoGovernor,
    NotApproved,
    NotRegistered,
    PlayerPaused,
    Ready,
}

/// <param name="GovernorId">The linked ID, or null when there is none.</param>
public sealed record ClaimEligibility(ClaimCase Case, string? GovernorId);

/// <summary>Why a claim run ended before the codes ran out. <see cref="None"/>: every code it was given was tried.</summary>
public enum ClaimStop
{
    None,
    Paused,
    Postponed,
    CapReached,
    NotEligible,
    Busy,
}

/// <param name="Redeemed">Codes the game accepted now.</param>
/// <param name="Already">Codes the player had redeemed before.</param>
/// <param name="Attention">Codes that need the player's attention (dead, rejected, captcha, retries, errors).</param>
public sealed record ClaimAllResult(int Redeemed, int Already, int Attention, ClaimStop Stop);

/// <summary>
/// The per-user run locks of "Claim from Home". One per site (a singleton), not a static: user ids repeat across
/// databases, so a static would make two sites in one process (parallel tests) refuse each other's claims as busy.
/// </summary>
public sealed class HomeClaimRuns
{
    internal ConcurrentDictionary<long, SemaphoreSlim> Locks { get; } = new();
}

/// <summary>
/// "Claim from Home": redeems the active codes an approved governor has not redeemed yet, one after another. The
/// server re-checks eligibility on every run, so a forged form redeems nothing. One run per user at a time; a second
/// click while a run is going is refused.
/// </summary>
public sealed class HomeClaimService(
    GovernorLinkStore links,
    GovernorClaimStore claims,
    GiftCodePlayers players,
    GiftCodeStore codes,
    GiftRedeemService redeem,
    ISiteSettingsService settings,
    IAccessService access,
    HomeClaimRuns runs
)
{
    private static readonly ClaimAllResult NotEligible = new(0, 0, 0, ClaimStop.NotEligible);
    private static readonly ClaimAllResult Busy = new(0, 0, 0, ClaimStop.Busy);

    public async Task<ClaimEligibility> EligibilityAsync(long? userId, CancellationToken ct)
    {
        if (userId is not { } uid)
            return new ClaimEligibility(ClaimCase.SignedOut, null);
        if ((await links.GetAsync(uid, ct).ConfigureAwait(false))?.GovernorId is not { } gid)
            return new ClaimEligibility(ClaimCase.NoGovernor, null);
        if (!await claims.HasApprovedAsync(uid, gid, ct).ConfigureAwait(false))
            return new ClaimEligibility(ClaimCase.NotApproved, gid);
        if (await players.GetAsync(gid, ct).ConfigureAwait(false) is not { } player)
            return new ClaimEligibility(ClaimCase.NotRegistered, gid);
        if (player.Paused)
            return new ClaimEligibility(ClaimCase.PlayerPaused, gid);
        return new ClaimEligibility(ClaimCase.Ready, gid);
    }

    public async Task<ClaimAllResult> ClaimAllAsync(long? userId, CancellationToken ct)
    {
        if (userId is not { } uid)
            return NotEligible;

        var run = runs.Locks.GetOrAdd(uid, _ => new SemaphoreSlim(1, 1));
        if (!await run.WaitAsync(0).ConfigureAwait(false))
            return Busy;
        try
        {
            return await ClaimLockedAsync(uid, ct).ConfigureAwait(false);
        }
        finally
        {
            run.Release();
        }
    }

    private async Task<ClaimAllResult> ClaimLockedAsync(long uid, CancellationToken ct)
    {
        if (await EligibilityAsync(uid, ct).ConfigureAwait(false) is not { Case: ClaimCase.Ready, GovernorId: { } gid })
            return NotEligible;
        if (!await access.CanAsync(GiftCodeFeatures.Redeem, ct).ConfigureAwait(false))
            return NotEligible;

        var cap = Math.Max(0, (await settings.GetAsync(ct).ConfigureAwait(false)).HomeClaimMaxCodes);
        var due = await codes.ActiveUnredeemedAsync(gid, cap + 1, ct).ConfigureAwait(false);

        int redeemed = 0,
            already = 0,
            attention = 0;
        var stop = ClaimStop.None;
        foreach (var code in due.Take(cap))
        {
            // One code at a time: the game's rate limits and the owner's pause apply between codes.
            var (result, outcome) = await redeem.RedeemNowAsync(gid, code.Id, ct).ConfigureAwait(false);
            if (result == RedeemNowResult.Paused)
            {
                stop = ClaimStop.Paused;
                break;
            }
            if (result == RedeemNowResult.Postponed)
            {
                stop = ClaimStop.Postponed;
                break;
            }
            if (result == RedeemNowResult.NotRegistered)
            {
                stop = ClaimStop.NotEligible;
                break;
            }
            if (result == RedeemNowResult.CodeNotActive)
                continue;

            switch (outcome)
            {
                case RedeemOutcome.Success:
                    redeemed++;
                    break;
                case RedeemOutcome.AlreadyRedeemed:
                    already++;
                    break;
                default:
                    attention++;
                    break;
            }
        }

        if (stop == ClaimStop.None && due.Count > cap)
            stop = ClaimStop.CapReached;
        return new ClaimAllResult(redeemed, already, attention, stop);
    }
}
