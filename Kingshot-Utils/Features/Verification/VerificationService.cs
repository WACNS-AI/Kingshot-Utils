using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Verification;

/// <summary>
/// Faster verification (spec section 6.3): the player renames the governor to include a short code, the site reads the name from game
/// data and grants verification through <see cref="IGovernorVerification"/>. This piece has the rename path; the screenshot path (S8-g)
/// adds methods to this interface and shares <see cref="DecideReviewAsync"/>.
/// </summary>
public interface IVerificationService
{
    /// <summary>A code for the account's linked player. Idempotent: an open code is returned unchanged.</summary>
    Task<StartResult> StartRenameAsync(long userId, CancellationToken ct = default);

    /// <summary>A code for an ID another account holds: files a claim proven by rename (no screenshot) and its attempt.</summary>
    Task<StartResult> StartRenameForClaimAsync(long userId, string governorId, CancellationToken ct = default);

    Task<CheckOutcome> CheckRenameAsync(long userId, long attemptId, CancellationToken ct = default);

    /// <summary>The account's open rename code that has not run out, or null.</summary>
    Task<VerificationAttempt?> OpenRenameAsync(long userId, CancellationToken ct = default);

    Task CancelAsync(long userId, long attemptId, CancellationToken ct = default);

    Task<ReviewResult> DecideReviewAsync(long attemptId, bool approve, string? note, string by, CancellationToken ct = default);
}

public sealed class VerificationService(
    VerificationAttemptStore attempts,
    GovernorLinkStore links,
    GovernorClaimStore claims,
    GovernorVerification verification,
    IMightPulseRefresher refresher,
    IPlayerPrivacy privacy,
    ISettings settings,
    ISiteSettingsService siteSettings,
    IMySqlDb db,
    IDomainEventPublisher events,
    TimeProvider time,
    ILogger<VerificationService>? logger = null
) : IVerificationService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<VerificationAttempt?> OpenRenameAsync(long userId, CancellationToken ct = default)
    {
        var open = await attempts.OpenAsync(userId, AttemptMethods.RenameCode, ct).ConfigureAwait(false);
        return open is { } a && a.ExpiresUtc > Now ? a : null;
    }

    private async Task<StartState?> OffAsync(CancellationToken ct)
    {
        if (!await settings.GetAsync(VerifySettings.Enabled, ct).ConfigureAwait(false))
            return StartState.Disabled;
        return await settings.GetAsync(VerifySettings.RenameEnabled, ct).ConfigureAwait(false) ? null : StartState.RenameOff;
    }

    public async Task<StartResult> StartRenameAsync(long userId, CancellationToken ct = default)
    {
        if (await OffAsync(ct).ConfigureAwait(false) is { } off)
            return new(off);
        if (await links.GetAsync(userId, ct).ConfigureAwait(false) is not { } link)
            return new(StartState.NotLinked);
        if (await verification.IsVerifiedAsync(userId, link.GovernorId, ct).ConfigureAwait(false))
            return new(StartState.AlreadyVerified);
        return await StartCoreAsync(userId, link.GovernorId, null, ct).ConfigureAwait(false);
    }

    public async Task<StartResult> StartRenameForClaimAsync(long userId, string governorId, CancellationToken ct = default)
    {
        if (await OffAsync(ct).ConfigureAwait(false) is { } off)
            return new(off);
        var site = await siteSettings.GetAsync(ct).ConfigureAwait(false);
        if (!site.ClaimsEnabled)
            return new(StartState.ClaimsOff);
        var holder = await links.HolderOfAsync(governorId, ct).ConfigureAwait(false);
        if (holder is null || holder == userId)
            return new(StartState.NotHeld);

        // The same claim, still open and not run out: return it unchanged.
        var open = await attempts.OpenAsync(userId, AttemptMethods.RenameCode, ct).ConfigureAwait(false);
        if (open is { ClaimId: not null } a && a.GovernorId == governorId && a.ExpiresUtc > Now)
            return new(StartState.Existing, a);

        if (await CapReachedAsync(userId, ct).ConfigureAwait(false) is { } wait)
            return new(StartState.RateLimited, null, wait);
        if (open is not null)
            await attempts.SetStatusAsync(open.Id, AttemptStatuses.Cancelled, null, "user", Now, ct).ConfigureAwait(false);
        await claims.WithdrawOpenRenameAsync(userId, governorId, ct).ConfigureAwait(false);
        var (claimId, _) = await claims.TryCreateRenameClaimAsync(governorId, userId, holder, site.ClaimMaxOpenPerAccount, ct).ConfigureAwait(false);
        if (claimId is not { } cid)
            return new(StartState.ClaimLimit);
        var result = await StartCoreAsync(userId, governorId, cid, ct).ConfigureAwait(false);
        if (result.Attempt is { } made)
            await claims.SetAttemptAsync(cid, made.Id, ct).ConfigureAwait(false);
        return result;
    }

    /// <summary>The minutes until the account may ask for a new code, or null while it may.</summary>
    private async Task<int?> CapReachedAsync(long userId, CancellationToken ct)
    {
        var cap = await settings.GetAsync(VerifySettings.AttemptsPerDay, ct).ConfigureAwait(false);
        var since = Now.AddHours(-24);
        if (await attempts.CreatedSinceAsync(userId, AttemptMethods.RenameCode, since, ct).ConfigureAwait(false) < cap)
            return null;
        var oldest = await attempts.OldestCreatedSinceAsync(userId, AttemptMethods.RenameCode, since, ct).ConfigureAwait(false);
        return RenameCodeRules.MinutesUntil((oldest ?? Now).AddHours(24), Now);
    }

    private async Task<StartResult> StartCoreAsync(long userId, string governorId, long? claimId, CancellationToken ct)
    {
        var now = Now;
        var open = await attempts.OpenAsync(userId, AttemptMethods.RenameCode, ct).ConfigureAwait(false);
        if (open is not null)
        {
            if (open.ExpiresUtc > now && open.GovernorId == governorId && open.ClaimId == claimId)
                return new(StartState.Existing, open);
            // Run out, or for another player: it ends here and a new code starts.
            await attempts
                .SetStatusAsync(open.Id, open.ExpiresUtc <= now ? AttemptStatuses.Expired : AttemptStatuses.Cancelled, null, "user", now, ct)
                .ConfigureAwait(false);
        }

        if (claimId is null && await CapReachedAsync(userId, ct).ConfigureAwait(false) is { } wait)
            return new(StartState.RateLimited, null, wait);

        var length = await settings.GetAsync(VerifySettings.CodeLength, ct).ConfigureAwait(false);
        var ttl = await settings.GetAsync(VerifySettings.TtlMinutes, ct).ConfigureAwait(false);
        var code = RenameCodeRules.NewCode(length);
        var id = await attempts.InsertAsync(userId, governorId, AttemptMethods.RenameCode, code, claimId, now, now.AddMinutes(ttl), ct).ConfigureAwait(false);
        return new(StartState.Started, await attempts.GetAsync(id, ct).ConfigureAwait(false));
    }

    public async Task CancelAsync(long userId, long attemptId, CancellationToken ct = default)
    {
        if (await attempts.GetAsync(attemptId, ct).ConfigureAwait(false) is { } a && a.UserId == userId && a.IsOpen)
            await attempts.SetStatusAsync(a.Id, AttemptStatuses.Cancelled, null, "user", Now, ct).ConfigureAwait(false);
    }

    public async Task<CheckOutcome> CheckRenameAsync(long userId, long attemptId, CancellationToken ct = default)
    {
        if (!await settings.GetAsync(VerifySettings.Enabled, ct).ConfigureAwait(false))
            return new(CheckState.Disabled, null);
        if (!await settings.GetAsync(VerifySettings.RenameEnabled, ct).ConfigureAwait(false))
            return new(CheckState.RenameOff, null);

        var a = await attempts.GetAsync(attemptId, ct).ConfigureAwait(false);
        if (a is null || a.UserId != userId || a.Method != AttemptMethods.RenameCode || !a.IsOpen)
            return new(CheckState.NotOpen, a is { } x && x.UserId == userId ? x : null);
        var now = Now;
        if (a.ExpiresUtc <= now)
        {
            await attempts.SetStatusAsync(a.Id, AttemptStatuses.Expired, null, "expired", now, ct).ConfigureAwait(false);
            return new(CheckState.Expired, a);
        }

        // The pair must still hold: the account's link (own ID) or its open claim (an ID another account holds).
        var stillHolds = a.ClaimId is { } cid
            ? await claims.GetAsync(cid, ct).ConfigureAwait(false) is { Status: GovernorClaimStatus.Open }
            : await links.GetAsync(userId, ct).ConfigureAwait(false) is { } link && link.GovernorId == a.GovernorId;
        if (!stillHolds)
        {
            await attempts.SetStatusAsync(a.Id, AttemptStatuses.Cancelled, null, "pair-changed", now, ct).ConfigureAwait(false);
            return new(CheckState.NotOpen, a);
        }

        // Take the check first, under a lock, so concurrent presses cannot all pass the limits before any of them has been counted.
        var maxChecks = await settings.GetAsync(VerifySettings.MaxChecks, ct).ConfigureAwait(false);
        var perHour = await settings.GetAsync(VerifySettings.ChecksPerHour, ct).ConfigureAwait(false);
        var (reservation, reserved, windowStart) = await attempts.ReserveCheckAsync(userId, a.Id, maxChecks, perHour, now, ct).ConfigureAwait(false);
        switch (reservation)
        {
            case VerificationAttemptStore.Reservation.UsedUp:
                return new(CheckState.UsedUp, a);
            case VerificationAttemptStore.Reservation.RateLimited:
                return new(CheckState.RateLimited, a, RetryMinutes: RenameCodeRules.MinutesUntil((windowStart ?? now).AddHours(1), now));
            case VerificationAttemptStore.Reservation.NotOpen:
                return new(CheckState.NotOpen, a);
        }

        // A live read of the player; only an Ok answer replaces the stored copy (and the opt-out list still stops that save).
        MightPulseResult<object> read;
        try
        {
            using var source = ApiCallSource.Use(ApiCallSource.Verify);
            read = await refresher
                .RefreshAsync(new PlayerResource(a.GovernorId, PlayerIdType.GovernorId), CallPriority.Interactive, userId, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "The rename check of attempt {Attempt} could not read the player", a.Id);
            read = new(MightPulseStatus.Unavailable);
        }

        var dto = read.Value as PlayerDto;
        var answeredId = dto?.GovernorId ?? dto?.Player?.GovernorId;
        var idMatches = answeredId is { } g && RenameCodeRules.Invariant(g) == a.GovernorId;
        var result = RenameCodeRules.Judge(read.Status, idMatches, dto?.NickName, a.Code, dto?.Fresh, dto?.CachedAtUtc, a.CreatedUtc, out var passed);
        if (!await attempts.SetResultAsync(a.Id, result, ct).ConfigureAwait(false))
            return new(CheckState.NotOpen, a);
        var left = Math.Max(0, maxChecks - reserved);
        var current = a with { Checks = reserved, LastResult = result, LastCheckUtc = now };

        if (passed)
            return await PassAsync(current, left, ct).ConfigureAwait(false);

        var pollSeconds = await settings.GetAsync(VerifySettings.PollSeconds, ct).ConfigureAwait(false);
        // An opted-out player's name is never shown, even to the account linked to it (the link is not proof).
        var optedOut = await privacy.IsOptedOutAsync(PlayerRef.OfGovernor(a.GovernorId), ct).ConfigureAwait(false);
        var seen = optedOut ? null : dto?.NickName;
        return result switch
        {
            AttemptResults.NotFresh => new(CheckState.NotFresh, current, RetrySeconds: pollSeconds, ChecksLeft: left),
            AttemptResults.NotFound => new(CheckState.NotFound, current, ChecksLeft: left),
            AttemptResults.ApiDown => new(CheckState.ApiDown, current, ChecksLeft: left),
            _ => new(CheckState.NameMissing, current, seen, pollSeconds, ChecksLeft: left),
        };
    }

    private async Task<CheckOutcome> PassAsync(VerificationAttempt a, int left, CancellationToken ct)
    {
        var now = Now;
        if (a.ClaimId is { } claimId)
            return await PassClaimAsync(a, claimId, left, ct).ConfigureAwait(false);

        // Own free ID: the attempt and the grant commit together.
        var done = false;
        IReadOnlyList<long> superseded = [];
        await db.InTransactionAsync(
                async (conn, tx) =>
                {
                    done = false;
                    superseded = [];
                    if (!await VerificationAttemptStore.SetStatusInTxAsync(conn, tx, a.Id, AttemptStatuses.Passed, AttemptMethods.RenameCode, now, ct).ConfigureAwait(false))
                        return;
                    superseded = await verification.GrantInTxAsync(conn, tx, a.UserId, a.GovernorId, VerificationMethods.RenameCode, null, ct).ConfigureAwait(false);
                    done = true;
                },
                ct
            )
            .ConfigureAwait(false);
        if (!done)
            return new(CheckState.NotOpen, a);
        await verification.PublishGrantedAsync(a.UserId, a.GovernorId, VerificationMethods.RenameCode, superseded, ct).ConfigureAwait(false);
        await events.PublishAsync(new VerificationAttemptPassed(a.UserId, a.GovernorId, AttemptMethods.RenameCode, now), ct).ConfigureAwait(false);
        return new(CheckState.Passed, a with { Status = AttemptStatuses.Passed }, ChecksLeft: left);
    }

    /// <summary>A passed rename on an ID another account holds: what happens follows the owner's settings.</summary>
    private async Task<CheckOutcome> PassClaimAsync(VerificationAttempt a, long claimId, int left, CancellationToken ct)
    {
        var now = Now;
        var holder = await links.HolderOfAsync(a.GovernorId, ct).ConfigureAwait(false);
        var holderStrong = false;
        if (holder is { } h && h != a.UserId && await verification.GetAsync(h, ct).ConfigureAwait(false) is { } held && held.GovernorId == a.GovernorId)
            holderStrong = MeRoles.ParseMethods((await siteSettings.GetAsync(ct).ConfigureAwait(false)).MeOfficerMethods).Contains(held.Method);
        var mode = holderStrong
            ? await settings.GetAsync(VerifySettings.ClaimOverVerified, ct).ConfigureAwait(false)
            : await settings.GetAsync(VerifySettings.AutoApproveClaims, ct).ConfigureAwait(false) ? VerifySettings.ClaimAuto : VerifySettings.ClaimQueue;

        switch (mode)
        {
            case VerifySettings.ClaimAuto:
                if (await claims.ApproveAsync(claimId, "auto: rename-code", ct).ConfigureAwait(false) != ClaimDecisionResult.Done)
                {
                    await attempts.SetStatusAsync(a.Id, AttemptStatuses.Cancelled, null, "claim-closed", now, ct).ConfigureAwait(false);
                    return new(CheckState.NotOpen, a);
                }

                // The approval granted method "claim"; the rename is the stronger proof, so the upsert replaces it.
                await verification.GrantAsync(a.UserId, a.GovernorId, VerificationMethods.RenameCode, claimId, ct).ConfigureAwait(false);
                await claims.SetAutoResultAsync(claimId, "rename-code approved", ct).ConfigureAwait(false);
                await attempts.SetStatusAsync(a.Id, AttemptStatuses.Passed, null, AttemptMethods.RenameCode, now, ct).ConfigureAwait(false);
                await events.PublishAsync(new VerificationAttemptPassed(a.UserId, a.GovernorId, AttemptMethods.RenameCode, now), ct).ConfigureAwait(false);
                return new(CheckState.Passed, a with { Status = AttemptStatuses.Passed }, ChecksLeft: left);
            case VerifySettings.ClaimRefuse:
                await claims.RejectAsync(claimId, "rename-code passed, but this ID is held by a verified account", ct).ConfigureAwait(false);
                await claims.SetAutoResultAsync(claimId, "rename-code refused", ct).ConfigureAwait(false);
                await attempts.SetStatusAsync(a.Id, AttemptStatuses.Failed, AttemptResults.Refused, AttemptMethods.RenameCode, now, ct).ConfigureAwait(false);
                await events.PublishAsync(new VerificationAttemptFailed(a.UserId, a.GovernorId, AttemptResults.Refused, now), ct).ConfigureAwait(false);
                return new(CheckState.Refused, a with { Status = AttemptStatuses.Failed }, ChecksLeft: left);
            default:
                await claims.SetAutoResultAsync(claimId, "rename-code passed", ct).ConfigureAwait(false);
                await attempts.SetStatusAsync(a.Id, AttemptStatuses.Passed, null, AttemptMethods.RenameCode, now, ct).ConfigureAwait(false);
                await events.PublishAsync(new VerificationAttemptPassed(a.UserId, a.GovernorId, AttemptMethods.RenameCode, now), ct).ConfigureAwait(false);
                return new(CheckState.PassedForOwner, a with { Status = AttemptStatuses.Passed }, ChecksLeft: left);
        }
    }

    public async Task<ReviewResult> DecideReviewAsync(long attemptId, bool approve, string? note, string by, CancellationToken ct = default)
    {
        var a = await attempts.GetAsync(attemptId, ct).ConfigureAwait(false);
        if (a is null || a.Status != AttemptStatuses.Review)
            return ReviewResult.NotInReview;
        var now = Now;
        if (!await attempts.SetStatusAsync(a.Id, approve ? AttemptStatuses.Passed : AttemptStatuses.Failed, null, by, now, ct).ConfigureAwait(false))
            return ReviewResult.NotInReview;

        if (approve)
        {
            var granted = true;
            if (a.ClaimId is { } cid)
                granted = await claims.ApproveAsync(cid, note, ct).ConfigureAwait(false) == ClaimDecisionResult.Done;
            if (granted)
                await verification.GrantAsync(a.UserId, a.GovernorId, a.Method, a.ClaimId, ct).ConfigureAwait(false);
            await events.PublishAsync(new VerificationAttemptPassed(a.UserId, a.GovernorId, a.Method, now), ct).ConfigureAwait(false);
        }
        else
        {
            if (a.ClaimId is { } cid)
                await claims.RejectAsync(cid, note, ct).ConfigureAwait(false);
            await events.PublishAsync(new VerificationAttemptFailed(a.UserId, a.GovernorId, "rejected", now), ct).ConfigureAwait(false);
        }

        // The pictures go with the decision, whichever way it went.
        await attempts.DeleteImagesOfAsync(a.Id, ct).ConfigureAwait(false);
        return ReviewResult.Done;
    }
}
