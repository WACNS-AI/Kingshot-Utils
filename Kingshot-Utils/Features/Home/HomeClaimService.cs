using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Features.Me;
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

/// <param name="RunId">The run that was started, or the user's active run when <paramref name="Refused"/> is <see cref="ClaimStop.Busy"/>; null when none.</param>
/// <param name="Refused"><see cref="ClaimStop.None"/> when a run was started or there was nothing to claim.</param>
public sealed record ClaimStart(long? RunId, ClaimStop Refused);

/// <summary>
/// "Claim from Home": starts a claim run for the active codes an approved governor has not redeemed yet; the background
/// worker redeems them one after another. The server re-checks eligibility on every start, so a forged form starts
/// nothing. One run per user at a time; a second press while a run is going starts nothing.
/// </summary>
public sealed class HomeClaimService(
    GovernorLinkStore links,
    IGovernorVerification verifications,
    IEligibility eligibility,
    GiftCodePlayers players,
    GiftCodeStore codes,
    ISiteSettingsService settings,
    IAccessService access,
    ClaimRunStore runs,
    ClaimRunWorker worker
)
{
    public async Task<ClaimEligibility> EligibilityAsync(long? userId, CancellationToken ct)
    {
        if (userId is not { } uid)
            return new ClaimEligibility(ClaimCase.SignedOut, null);
        if ((await links.GetAsync(uid, ct).ConfigureAwait(false))?.GovernorId is not { } gid)
            return new ClaimEligibility(ClaimCase.NoGovernor, null);

        // The one rule (giftcodes.claim-all): the Home card, /gift-codes/me and the claim POST all ask it. This service is given a user, not a
        // request, so it states who that user is: the linked ID and how it was verified, from the stores.
        var proof = await verifications.GetAsync(uid, ct).ConfigureAwait(false);
        var me = MeContext.Anonymous with
        {
            Visitor = MeVisitor.User,
            UserId = uid,
            Level = proof is null ? VerificationLevel.Linked : VerificationLevel.Verified,
            VerificationMethod = proof?.Method,
            Governor = new MeGovernor(gid, null, null, null, null, null, null, false, null),
        };
        var decision = await eligibility
            .EvaluateForAsync(new EligibilityRequest(EligibilityActions.GiftCodesClaimAll, null), me, ct)
            .ConfigureAwait(false);
        if (!decision.Allowed)
            return new ClaimEligibility(ClaimCase.NotApproved, gid);
        if (await players.GetAsync(gid, ct).ConfigureAwait(false) is not { } player)
            return new ClaimEligibility(ClaimCase.NotRegistered, gid);
        if (player.Paused)
            return new ClaimEligibility(ClaimCase.PlayerPaused, gid);
        return new ClaimEligibility(ClaimCase.Ready, gid);
    }

    /// <summary>The user's newest run when it is still active or ended within the owner's ClaimResultShownMinutes; else null.</summary>
    public async Task<ClaimRun?> RecentRunAsync(long? userId, DateTimeOffset now, CancellationToken ct)
    {
        if (userId is not { } uid || await runs.LatestAsync(uid, ct).ConfigureAwait(false) is not { } run)
            return null;
        if (run.Active)
            return run;
        var shown = TimeSpan.FromMinutes((await settings.GetAsync(ct).ConfigureAwait(false)).ClaimResultShownMinutes);
        return run.FinishedUtc is { } ended && now - ended <= shown ? run : null;
    }

    public async Task<ClaimStart> StartAsync(long? userId, CancellationToken ct)
    {
        if (userId is not { } uid)
            return new ClaimStart(null, ClaimStop.NotEligible);
        if (await EligibilityAsync(uid, ct).ConfigureAwait(false) is not { Case: ClaimCase.Ready, GovernorId: { } gid })
            return new ClaimStart(null, ClaimStop.NotEligible);
        if (!await access.CanAsync(GiftCodeFeatures.Redeem, ct).ConfigureAwait(false))
            return new ClaimStart(null, ClaimStop.NotEligible);

        var cap = Math.Max(0, (await settings.GetAsync(ct).ConfigureAwait(false)).HomeClaimMaxCodes);
        var due = await codes.ActiveUnredeemedAsync(gid, cap + 1, ct).ConfigureAwait(false);
        if (due.Count == 0)
            return new ClaimStart(null, ClaimStop.None);

        var runId = await runs.TryStartAsync(uid, gid, due.Take(cap).Select(c => (c.Id, c.Code)).ToList(), due.Count > cap, ct)
            .ConfigureAwait(false);
        if (runId is not { } id)
            return new ClaimStart((await runs.LatestAsync(uid, ct).ConfigureAwait(false))?.Id, ClaimStop.Busy);

        worker.Enqueue(id);
        return new ClaimStart(id, ClaimStop.None);
    }
}
