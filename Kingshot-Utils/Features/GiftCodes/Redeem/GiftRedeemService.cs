using Kingshot_Utils.Features.Privacy;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>The stored result of one code for one player. Status: queued, success, already, invalid_id, rejected, failed, manual.</summary>
public sealed record RedemptionRow(
    long CodeId,
    string Code,
    string GovernorId,
    string Status,
    int Attempts,
    string? LastMessage,
    DateTime UpdatedUtc
);

/// <summary>Work due now: one code for one registered, unpaused player.</summary>
public sealed record DueRedemption(long CodeId, string Code, string GovernorId, int? Kid, int Attempts, string Via = GiftRedeemService.ViaQueue);

/// <summary>
/// The auto-redeem queue finished a code for a player (<see cref="Outcome"/>: success, already, rejected, invalid_id or manual).
/// Raised once per (code, player), from the SQL transition out of "queued", so a retry cannot raise it twice. S6 turns it into
/// "auto-claimed for you"; the receipts panel on /gift-codes reads the same rows.
/// </summary>
public sealed record GiftCodeAutoClaimed(string GovernorId, long CodeId, string Code, string Outcome, DateTime OccurredUtc) : IDomainEvent;

/// <summary>One line of "Claimed for you": a code the queue claimed (status success) or one that needs the player (manual, invalid_id, rejected).</summary>
public sealed record GiftReceipt(long CodeId, string Code, string Status, DateTime AtUtc)
{
    public bool NeedsPlayer => Status != "success";
}

/// <summary>A pause every node respects. <see cref="PausedUntilUtc"/> null with a reason: until the owner resumes.</summary>
public sealed record RedeemState(string? PauseReason, DateTime? PausedUntilUtc, DateTime? LastSyncUtc)
{
    public bool IsPaused(DateTime now) => PauseReason is not null && (PausedUntilUtc is null || PausedUntilUtc > now);
}

/// <summary>Per-code progress for admin.</summary>
public sealed record CodeProgress(
    long CodeId,
    string Code,
    long Queued,
    long Paused,
    long Success,
    long Already,
    long InvalidId,
    long Rejected,
    long Failed,
    long Manual
);

public sealed record CodeClaimPlayer(string GovernorId, string? Nickname, string? AllianceTag, DateTime UpdatedUtc);

public enum RedeemNowResult
{
    Done,
    NotRegistered,
    CodeNotActive,
    Paused,
    Postponed,
}

/// <summary>
/// The auto-redeem queue. Every (published code, registered player) pair gets one row; queued rows are the work left, so
/// a restart resumes. Each result is written as soon as it is known. Failures are retried after the owner's delay up to
/// the owner's count; an ID is paused after the owner's number of "invalid ID" answers; a code the game calls dead is
/// ended for everyone; a "slow down" answer, or a proxy that fails, cools that exit for the delay and the row goes to the
/// next exit (all runs pause only when every exit is cooling down); a captcha answer pauses them until the owner
/// resumes. Nothing here throws into a page: callers get an outcome.
/// </summary>
[ListsPlayers(PrivacySurface.Code)]
public sealed class GiftRedeemService(
    IMySqlDb db,
    IGiftCodeRedeemer redeemer,
    IRedeemExits exits,
    GiftCodeStore codes,
    IMightPulseClient mightPulse,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    IEligibility eligibility,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<GiftRedeemService>? logger = null,
    IDomainEventPublisher? events = null
)
{
    /// <summary>Who caused a redemption (column <c>via</c>): the auto-redeem queue (the only source of receipts), a Claim all / Redeem now run, or the owner's inline redeem.</summary>
    public const string ViaQueue = "queue";

    public const string ViaRun = "run";
    public const string ViaOwner = "owner";

    /// <summary>The statuses that end a queued row and raise <see cref="GiftCodeAutoClaimed"/> (a retry or a "failed" does not).</summary>
    private static readonly HashSet<string> FinalStatuses = ["success", "already", "rejected", "invalid_id", "manual"];

    public const string PauseRateLimit = "rate-limit";

    /// <summary>Every exit (direct connection and proxies) is cooling down after slow-down answers or proxy failures.</summary>
    public const string PauseExits = "exits";
    public const string PauseCaptcha = "captcha";
    public const string PauseOwner = "owner";
    public const string PlayerPausedInvalid = "invalid";
    public const string PlayerPausedOwner = "owner";

    /// <summary>
    /// Registered by an anonymous visitor before registering needed sign-in (migration 0032). Paused until the account
    /// holding the ID registers it again.
    /// </summary>
    public const string PlayerPausedReregister = "reregister";

    /// <summary>No longer on the roster of the synced alliance it is tagged with; resumed if the player is back.</summary>
    public const string PlayerPausedLeft = "left";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static DateTime? Utc(DateTime? d) => d is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    // ------------------------------------------------------------------ queue --

    /// <summary>Queues a newly published code for every registered player who is not paused.</summary>
    public Task<int> EnqueueCodeAsync(long codeId, CancellationToken ct = default) =>
        db.ExecuteAsync(
            """
            INSERT IGNORE INTO gift_code_redemptions (code_id, governor_id, status, attempts, next_attempt_utc, updated_utc)
            SELECT @codeId, governor_id, 'queued', 0, @now, @now FROM gift_code_players WHERE paused = FALSE
            """,
            new { codeId, now = Now },
            ct
        );

    /// <summary>Queues every code still on the list for one player (a late registration gets the active codes).</summary>
    public Task<int> EnqueuePlayerAsync(string governorId, CancellationToken ct = default) =>
        db.ExecuteAsync(
            """
            INSERT IGNORE INTO gift_code_redemptions (code_id, governor_id, status, attempts, next_attempt_utc, updated_utc)
            SELECT id, @governorId, 'queued', 0, @now, @now FROM gift_codes
            WHERE status = 'active' AND (expires_utc IS NULL OR expires_utc > @now)
            """,
            new { governorId, now = Now },
            ct
        );

    private sealed class DueRow
    {
        public long CodeId { get; set; }
        public string Code { get; set; } = "";
        public string GovernorId { get; set; } = "";
        public int? Kid { get; set; }
        public int Attempts { get; set; }
        public string Via { get; set; } = ViaQueue;
    }

    /// <summary>Queued work whose time has come, for active codes and unpaused players, oldest first.</summary>
    public async Task<IReadOnlyList<DueRedemption>> DueAsync(int limit, CancellationToken ct = default) => (
            await db.QueryAsync<DueRow>(
                """
                SELECT r.code_id AS CodeId, c.code AS Code, r.governor_id AS GovernorId, p.kid AS Kid, r.attempts AS Attempts, r.via AS Via
                FROM gift_code_redemptions r
                JOIN gift_codes c ON c.id = r.code_id
                JOIN gift_code_players p ON p.governor_id = r.governor_id
                WHERE r.status = 'queued' AND r.next_attempt_utc <= @now AND p.paused = FALSE
                  AND (r.processing_until_utc IS NULL OR r.processing_until_utc <= UTC_TIMESTAMP(6))
                  AND c.status = 'active' AND (c.expires_utc IS NULL OR c.expires_utc > @now)
                ORDER BY r.next_attempt_utc, r.code_id, r.governor_id
                LIMIT @limit
                """,
                new { now = Now, limit },
                ct: ct
            )
        ).Select(r => new DueRedemption(r.CodeId, r.Code, r.GovernorId, r.Kid, r.Attempts, r.Via)).ToList();

    /// <summary>
    /// Redeems one due row and stores the result. Returns the game's outcome, or null when the row was put off without
    /// asking the game (the player's kingdom is still unknown because MightPulse is down).
    /// </summary>
    public Task<RedeemOutcome?> ProcessAsync(DueRedemption due, CancellationToken ct = default) =>
        ProcessAsync(due, runNow: false, ct);

    private async Task<RedeemOutcome?> ProcessAsync(DueRedemption due, bool runNow, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var token = Guid.NewGuid().ToString("N");
        var claim = new { due.CodeId, due.GovernorId, due.Attempts, token, runNow, now = Now };
        var acquired = await db.ExecuteAsync(
            """
            UPDATE gift_code_redemptions r
            JOIN gift_code_players p ON p.governor_id = r.governor_id
            JOIN gift_codes c ON c.id = r.code_id
            SET r.processing_token = @token, r.processing_until_utc = UTC_TIMESTAMP(6) + INTERVAL 5 MINUTE
            WHERE r.code_id = @CodeId AND r.governor_id = @GovernorId AND r.status = 'queued' AND r.attempts = @Attempts
                AND (@runNow OR r.next_attempt_utc <= @now)
                AND (r.processing_until_utc IS NULL OR r.processing_until_utc <= UTC_TIMESTAMP(6))
                AND p.paused = FALSE AND c.status = 'active' AND (c.expires_utc IS NULL OR c.expires_utc > @now)
            """,
            claim,
            ct
        ).ConfigureAwait(false);
        if (acquired == 0)
            return null;

        // The work deadline leaves time to persist the result before another node can recover an abandoned claim.
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(4), time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            return await ProcessClaimedAsync(due, token, s, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            try
            {
                await db.ExecuteAsync(
                    """
                    UPDATE gift_code_redemptions SET processing_token = NULL, processing_until_utc = NULL
                    WHERE code_id = @CodeId AND governor_id = @GovernorId AND processing_token = @token
                    """,
                    claim,
                    CancellationToken.None
                ).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Could not release redemption claim for code {CodeId}", due.CodeId);
            }
        }
    }

    private async Task<RedeemOutcome?> ProcessClaimedAsync(DueRedemption due, string token, SiteSettings s, CancellationToken ct)
    {
        var delay = TimeSpan.FromMinutes(Math.Clamp(s.GiftRedeemRetryDelayMinutes, 1, 1440));
        var kid = due.Kid;
        if (kid is null)
        {
            switch (await LookUpAsync(due.GovernorId, s, ct).ConfigureAwait(false))
            {
                case LookupResult.Found found:
                    kid = found.Kid;
                    break;
                case LookupResult.NotFound:
                    await RecordInvalidAsync(due, token, "Not found by MightPulse", s, ct).ConfigureAwait(false);
                    return RedeemOutcome.InvalidId;
                case LookupResult.Ineligible:
                    await SetRowAsync(due, token, "queued", due.Attempts, Now + delay, "Player is outside the registration audience", ct)
                        .ConfigureAwait(false);
                    return null;
                default:
                    await SetRowAsync(due, token, "queued", due.Attempts, Now + delay, "Waiting for the player's kingdom", ct)
                        .ConfigureAwait(false);
                    return null;
            }
        }

        if (await exits.NextAsync(s, ct).ConfigureAwait(false) is not { } exit)
        {
            var ready = exits.ReadyAtUtc(s) ?? Now + delay;
            await SetRowAsync(due, token, "queued", due.Attempts, ready, "Waiting for a free connection", ct).ConfigureAwait(false);
            await PauseAsync(PauseExits, ready, ct).ConfigureAwait(false);
            return null;
        }

        try
        {
            // Asked after the wait for an exit and before every request: the expiry check (a captcha) or the owner may have
            // paused redemption while this batch ran. The row stays queued as it was.
            if ((await StateAsync(ct).ConfigureAwait(false)).IsPaused(Now))
                return null;

            RedeemAnswer answer;
            var started = time.GetTimestamp();
            try
            {
                answer = await redeemer.RedeemAsync(due.GovernorId, kid.Value, due.Code, exit, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger?.LogWarning(ex, "Redeeming a gift code failed unexpectedly");
                answer = new RedeemAnswer(RedeemOutcome.Failed, "Unexpected error");
            }

            exits.Record(exit, answer, time.GetElapsedTime(started));
            var now = Now;
            if (answer.Outcome == RedeemOutcome.RateLimited || answer.ExitProblem)
            {
                // Not the player's fault: no attempt counted. Only this exit waits out the delay; the row goes straight to
                // the next exit, and every run pauses only when no exit is left.
                exits.CoolDown(exit, s);
                if (answer.ExitProblem)
                    logger?.LogWarning("Gift-code proxy {Proxy} failed: {Message}", exit.Label, answer.Message);
                var readyAt = exits.ReadyAtUtc(s);
                await SetRowAsync(due, token, "queued", due.Attempts, readyAt ?? now, answer.Message, CancellationToken.None).ConfigureAwait(false);
                if (readyAt is { } until)
                    await PauseAsync(answer.ExitProblem ? PauseExits : PauseRateLimit, until, CancellationToken.None).ConfigureAwait(false);
                return answer.Outcome;
            }

            switch (answer.Outcome)
            {
                case RedeemOutcome.Success:
                    await SetRowAsync(due, token, "success", due.Attempts + 1, now, answer.Message, CancellationToken.None).ConfigureAwait(false);
                    await ResetInvalidAsync(due.GovernorId, CancellationToken.None).ConfigureAwait(false);
                    break;
                case RedeemOutcome.AlreadyRedeemed:
                    await SetRowAsync(due, token, "already", due.Attempts + 1, now, answer.Message, CancellationToken.None).ConfigureAwait(false);
                    await ResetInvalidAsync(due.GovernorId, CancellationToken.None).ConfigureAwait(false);
                    break;
                case RedeemOutcome.InvalidId:
                    await RecordInvalidAsync(due, token, answer.Message, s, ct).ConfigureAwait(false);
                    break;
                case RedeemOutcome.CodeDead:
                    await SetRowAsync(due, token, "rejected", due.Attempts + 1, now, answer.Message, CancellationToken.None).ConfigureAwait(false);
                    if (await codes.EndAsync(due.CodeId, CancellationToken.None).ConfigureAwait(false))
                        logger?.LogInformation("Gift code {Code} ended: the game answered {Answer}", due.Code, answer.Message);
                    break;
                case RedeemOutcome.Rejected:
                    await SetRowAsync(due, token, "rejected", due.Attempts + 1, now, answer.Message, CancellationToken.None).ConfigureAwait(false);
                    break;
                case RedeemOutcome.NeedsManual:
                    await SetRowAsync(due, token, "manual", due.Attempts + 1, now, answer.Message, CancellationToken.None).ConfigureAwait(false);
                    await PauseAsync(PauseCaptcha, null, CancellationToken.None).ConfigureAwait(false);
                    logger?.LogWarning("The gift-code service asked for a captcha; auto-redeem is paused until the owner resumes it");
                    break;
                default:
                    var attempts = due.Attempts + 1;
                    var final = attempts > Math.Clamp(s.GiftRedeemMaxRetries, 0, 10);
                    await SetRowAsync(due, token, final ? "failed" : "queued", attempts, now + delay, answer.Message, CancellationToken.None).ConfigureAwait(false);
                    break;
            }

            return answer.Outcome;
        }
        finally
        {
            exits.Release(exit);
        }
    }

    /// <summary>The "redeem this code now" button for a run (<see cref="ViaRun"/>): one code for one registered ID, right away (still paced).</summary>
    public Task<(RedeemNowResult Result, RedeemOutcome? Outcome)> RedeemNowAsync(string governorId, long codeId, CancellationToken ct = default) =>
        RedeemNowAsync(governorId, codeId, ViaRun, ct);

    /// <summary>Redeems one code for one registered ID right away (still paced); <paramref name="via"/> says who asked (<see cref="ViaRun"/> or <see cref="ViaOwner"/>).</summary>
    public async Task<(RedeemNowResult Result, RedeemOutcome? Outcome)> RedeemNowAsync(
        string governorId,
        long codeId,
        string via,
        CancellationToken ct = default
    )
    {
        if ((await StateAsync(ct).ConfigureAwait(false)).IsPaused(Now))
            return (RedeemNowResult.Paused, null);
        var player = await db.QuerySingleOrDefaultAsync<DueRow>(
                "SELECT governor_id AS GovernorId, kid AS Kid FROM gift_code_players WHERE governor_id = @governorId",
                new { governorId },
                ct: ct
            )
            .ConfigureAwait(false);
        if (player is null)
            return (RedeemNowResult.NotRegistered, null);
        var code = await codes.GetAsync(codeId, ct).ConfigureAwait(false);
        if (code is not { Status: GiftCodeStatus.Active } || code.ExpiresUtc is { } e && e <= Now)
            return (RedeemNowResult.CodeNotActive, null);

        await db.ExecuteAsync(
                """
                INSERT INTO gift_code_redemptions (code_id, governor_id, status, attempts, next_attempt_utc, updated_utc, via)
                VALUES (@codeId, @governorId, 'queued', 0, @now, @now, @via) AS new
                ON DUPLICATE KEY UPDATE
                    via = IF(gift_code_redemptions.status IN ('success','already')
                             OR gift_code_redemptions.processing_until_utc > UTC_TIMESTAMP(6), gift_code_redemptions.via, new.via),
                    status = IF(gift_code_redemptions.status IN ('success','already'), gift_code_redemptions.status, 'queued')
                """,
                new
                {
                    codeId,
                    governorId,
                    now = Now,
                    via,
                },
                ct
            )
            .ConfigureAwait(false);
        var attempts = await db.ExecuteScalarAsync<int>(
                "SELECT attempts FROM gift_code_redemptions WHERE code_id = @codeId AND governor_id = @governorId",
                new { codeId, governorId },
                ct
            )
            .ConfigureAwait(false);
        var outcome = await ProcessAsync(new DueRedemption(codeId, code.Code, governorId, player.Kid, attempts, via), runNow: true, ct).ConfigureAwait(false);
        return outcome is null ? (RedeemNowResult.Postponed, null) : (RedeemNowResult.Done, outcome);
    }

    /// <summary>
    /// Stores a queued row's result. Only a row still queued is written: one settled meanwhile (the expiry check recorded
    /// its player's claim) keeps its result.
    /// </summary>
    private async Task<int> SetRowAsync(DueRedemption due, string token, string status, int attempts, DateTime next, string? message, CancellationToken ct)
    {
        var now = Now;
        var changed = await db.ExecuteAsync(
            """
            UPDATE gift_code_redemptions SET status = @status, attempts = @attempts, next_attempt_utc = @next,
                last_message = @message, updated_utc = @now, redeemed_utc = IF(@status = 'success', @now, redeemed_utc)
            WHERE code_id = @CodeId AND governor_id = @GovernorId AND status = 'queued' AND processing_token = @token
            """,
            new
            {
                status,
                attempts,
                next,
                message = message is { Length: > 200 } ? message[..200] : message,
                now,
                due.CodeId,
                due.GovernorId,
                token,
            },
            ct
        ).ConfigureAwait(false);
        // Raised from the transition itself (one row changed), and only for the queue's own rows: a button press is not a receipt.
        // The attribution is read from the row that transitioned (the lease is still ours, so its via cannot change under us), not from the due copy.
        if (changed == 1 && FinalStatuses.Contains(status) && events is not null)
        {
            try
            {
                var via = await db.ExecuteScalarAsync<string>(
                    "SELECT via FROM gift_code_redemptions WHERE code_id = @CodeId AND governor_id = @GovernorId",
                    new { due.CodeId, due.GovernorId },
                    CancellationToken.None
                ).ConfigureAwait(false);
                if (via != ViaQueue)
                    return changed;
                await events.PublishAsync(new GiftCodeAutoClaimed(due.GovernorId, due.CodeId, due.Code, status, now), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "A GiftCodeAutoClaimed handler failed for code {CodeId}", due.CodeId);
            }
        }
        return changed;
    }

    private async Task RecordInvalidAsync(DueRedemption due, string token, string? message, SiteSettings s, CancellationToken ct)
    {
        if (await SetRowAsync(due, token, "invalid_id", due.Attempts + 1, Now, message, CancellationToken.None).ConfigureAwait(false) == 0)
            return;
        await db.ExecuteAsync(
                """
                UPDATE gift_code_players SET
                    paused_reason = IF(invalid_count + 1 >= @threshold AND paused = FALSE, @reason, paused_reason),
                    paused = IF(invalid_count + 1 >= @threshold, TRUE, paused),
                    invalid_count = invalid_count + 1, updated_utc = @now
                WHERE governor_id = @governorId
                """,
                new
                {
                    now = Now,
                    threshold = Math.Clamp(s.GiftRedeemPauseAfterInvalid, 1, 20),
                    reason = PlayerPausedInvalid,
                    governorId = due.GovernorId,
                },
                CancellationToken.None
            )
            .ConfigureAwait(false);
    }

    private Task ResetInvalidAsync(string governorId, CancellationToken ct) =>
        db.ExecuteAsync(
            "UPDATE gift_code_players SET invalid_count = 0 WHERE governor_id = @governorId AND invalid_count > 0",
            new { governorId },
            ct
        );

    // ------------------------------------------------------------------ lookups --

    private abstract record LookupResult
    {
        public sealed record Found(int Kid) : LookupResult;

        public sealed record NotFound : LookupResult;

        public sealed record Unknown : LookupResult;

        public sealed record Ineligible : LookupResult;
    }

    /// <summary>Fills in a player's kingdom (and name, unless the player is on the removal list) from MightPulse.</summary>
    private async Task<LookupResult> LookUpAsync(string governorId, SiteSettings s, CancellationToken ct)
    {
        MightPulseResult<MightPulse.Dtos.PlayerDto> result;
        try
        {
            result = await mightPulse
                .GetPlayerAsync(governorId, PlayerIncludes.Base, PlayerIdType.GovernorId, CallPriority.Background, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogInformation(ex, "MightPulse lookup for auto-redeem failed");
            return new LookupResult.Unknown();
        }

        if (result.Status == MightPulseStatus.NotFound)
            return new LookupResult.NotFound();
        if (!result.IsOk || result.Value!.Kid is not { } kid)
            return new LookupResult.Unknown();
        // The redeem-time re-check: no request here, and the registrant's sign-in is not asked again, only the target data (kingdom, alliance).
        var allowed = await eligibility
            .EvaluateTargetAsync(new EligibilityRequest(EligibilityActions.GiftCodesRegister, governorId, GovernorFactsReader.From(result.Value)), ct)
            .ConfigureAwait(false);
        if (!allowed.Allowed)
        {
            var source = await db.QuerySingleOrDefaultAsync<string>(
                "SELECT source FROM gift_code_players WHERE governor_id = @governorId", new { governorId }, ct: ct);
            if (source == GiftCodePlayers.SourceSelf)
                return new LookupResult.Ineligible();
        }

        var removed = await privacy
            .IsOptedOutAsync(governorId, result.Value.Uid?.ToString(System.Globalization.CultureInfo.InvariantCulture), ct)
            .ConfigureAwait(false);
        await db.ExecuteAsync(
                "UPDATE gift_code_players SET kid = @kid, nickname = @nick, alliance_tag = @tag, updated_utc = @now WHERE governor_id = @governorId",
                new
                {
                    kid = (int)kid,
                    nick = removed ? null : Cap(result.Value.NickName, 64),
                    tag = removed ? null : Cap(result.Value.Alliance?.Abbr, 16),
                    now = Now,
                    governorId,
                },
                ct
            )
            .ConfigureAwait(false);
        return new LookupResult.Found((int)kid);
    }

    private static string? Cap(string? s, int max) =>
        s is null ? null
        : s.Length <= max ? s
        : s[..max];

    // ------------------------------------------------------------------ state --

    private sealed class StateRow
    {
        public string? PauseReason { get; set; }
        public DateTime? PausedUntilUtc { get; set; }
        public DateTime? LastSyncUtc { get; set; }
    }

    public async Task<RedeemState> StateAsync(CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<StateRow>(
                "SELECT pause_reason AS PauseReason, paused_until_utc AS PausedUntilUtc, last_sync_utc AS LastSyncUtc FROM gift_redeem_state WHERE id = 1",
                ct: ct
            )
            .ConfigureAwait(false);
        return row is null
            ? new RedeemState(null, null, null)
            : new RedeemState(row.PauseReason, Utc(row.PausedUntilUtc), Utc(row.LastSyncUtc));
    }

    /// <summary>
    /// Pauses every run until <paramref name="untilUtc"/> (null: until resumed). A timed pause never replaces an open-ended one
    /// (the owner's or a captcha pause), so it can't quietly expire.
    /// </summary>
    public Task PauseAsync(string reason, DateTime? untilUtc, CancellationToken ct = default) =>
        db.ExecuteAsync(
            """
            UPDATE gift_redeem_state SET pause_reason = @reason, paused_until_utc = @untilUtc, updated_utc = @now
            WHERE id = 1 AND (@untilUtc IS NULL OR NOT (pause_reason IS NOT NULL AND paused_until_utc IS NULL))
            """,
            new
            {
                reason,
                untilUtc,
                now = Now,
            },
            ct
        );

    /// <summary>Resumes runs, and lets every cooling exit be tried again.</summary>
    public Task ResumeAsync(CancellationToken ct = default)
    {
        exits.ClearCoolDowns();
        return db.ExecuteAsync(
            "UPDATE gift_redeem_state SET pause_reason = NULL, paused_until_utc = NULL, updated_utc = @now WHERE id = 1",
            new { now = Now },
            ct
        );
    }

    public Task MarkSyncedAsync(CancellationToken ct = default) =>
        db.ExecuteAsync("UPDATE gift_redeem_state SET last_sync_utc = @now, updated_utc = @now WHERE id = 1", new { now = Now }, ct);

    // ------------------------------------------------------------------ reading --

    /// <summary>Progress of every code on the list, newest first.</summary>
    public Task<IReadOnlyList<CodeProgress>> ProgressAsync(CancellationToken ct = default) =>
        db.QueryAsync<CodeProgress>(
            """
            SELECT c.id AS CodeId, c.code AS Code,
                CAST(COALESCE(SUM(r.status = 'queued' AND p.paused = FALSE), 0) AS SIGNED) AS Queued,
                CAST(COALESCE(SUM(r.status = 'queued' AND p.paused = TRUE), 0) AS SIGNED) AS Paused,
                CAST(COALESCE(SUM(r.status = 'success'), 0) AS SIGNED) AS Success,
                CAST(COALESCE(SUM(r.status = 'already'), 0) AS SIGNED) AS Already,
                CAST(COALESCE(SUM(r.status = 'invalid_id'), 0) AS SIGNED) AS InvalidId,
                CAST(COALESCE(SUM(r.status = 'rejected'), 0) AS SIGNED) AS Rejected,
                CAST(COALESCE(SUM(r.status = 'failed'), 0) AS SIGNED) AS Failed,
                CAST(COALESCE(SUM(r.status = 'manual'), 0) AS SIGNED) AS Manual
            FROM gift_codes c LEFT JOIN gift_code_redemptions r ON r.code_id = c.id
            LEFT JOIN gift_code_players p ON p.governor_id = r.governor_id
            WHERE c.status = 'active' AND (c.expires_utc IS NULL OR c.expires_utc > @now)
            GROUP BY c.id, c.code, c.published_utc
            ORDER BY c.published_utc DESC, c.id DESC
            """,
            new { now = Now },
            ct: ct
        );

    /// <summary>Progress for one active code without scanning every code's redemption rows.</summary>
    public Task<CodeProgress?> ProgressForCodeAsync(long codeId, CancellationToken ct = default) =>
        db.QuerySingleOrDefaultAsync<CodeProgress>(
            """
            SELECT c.id AS CodeId, c.code AS Code,
                CAST(COALESCE(SUM(r.status = 'queued' AND p.paused = FALSE), 0) AS SIGNED) AS Queued,
                CAST(COALESCE(SUM(r.status = 'queued' AND p.paused = TRUE), 0) AS SIGNED) AS Paused,
                CAST(COALESCE(SUM(r.status = 'success'), 0) AS SIGNED) AS Success,
                CAST(COALESCE(SUM(r.status = 'already'), 0) AS SIGNED) AS Already,
                CAST(COALESCE(SUM(r.status = 'invalid_id'), 0) AS SIGNED) AS InvalidId,
                CAST(COALESCE(SUM(r.status = 'rejected'), 0) AS SIGNED) AS Rejected,
                CAST(COALESCE(SUM(r.status = 'failed'), 0) AS SIGNED) AS Failed,
                CAST(COALESCE(SUM(r.status = 'manual'), 0) AS SIGNED) AS Manual
            FROM gift_codes c LEFT JOIN gift_code_redemptions r ON r.code_id = c.id
            LEFT JOIN gift_code_players p ON p.governor_id = r.governor_id
            WHERE c.id = @codeId AND c.status = 'active' AND (c.expires_utc IS NULL OR c.expires_utc > @now)
            GROUP BY c.id, c.code
            """,
            new { codeId, now = Now },
            ct: ct
        );

    /// <summary>Players with a successful or already-claimed result for one code, newest first; ties on the time break by governor ID.</summary>
    public async Task<KeysetPage<CodeClaimPlayer>> ClaimedPlayersAsync(
        long codeId,
        string status,
        KeysetRequest request,
        CancellationToken ct = default
    )
    {
        if (status is not ("success" or "already"))
            throw new ArgumentOutOfRangeException(nameof(status));
        var args = new DynamicParameters();
        args.Add("codeId", codeId);
        args.Add("status", status);
        var (seek, order) = request.Seek("r.updated_utc", "r.governor_id", args);
        args.Add("take", request.Take);
        var rows = await db.QueryAsync<ClaimPlayerRow>(
            $"""
            SELECT r.governor_id AS GovernorId, p.nickname AS Nickname, p.alliance_tag AS AllianceTag, r.updated_utc AS UpdatedUtc
            FROM gift_code_redemptions r
            LEFT JOIN gift_code_players p ON p.governor_id = r.governor_id
            WHERE r.code_id = @codeId AND r.status = @status{(seek is null ? "" : " AND " + seek)}
            ORDER BY {order}
            LIMIT @take
            """,
            args,
            ct: ct
        );
        var players = rows.Select(r => new CodeClaimPlayer(
                r.GovernorId,
                r.Nickname,
                r.AllianceTag,
                DateTime.SpecifyKind(r.UpdatedUtc, DateTimeKind.Utc)
            ))
            .ToList();
        return request.Finish(players, p => KeysetCursor.Format(p.UpdatedUtc, p.GovernorId));
    }

    private sealed class ClaimPlayerRow
    {
        public string GovernorId { get; set; } = "";
        public string? Nickname { get; set; }
        public string? AllianceTag { get; set; }
        public DateTime UpdatedUtc { get; set; }
    }

    /// <summary>Queued rows that a run would take (active codes, unpaused players), for the run-time estimate.</summary>
    public Task<long> PendingWorkAsync(CancellationToken ct = default) =>
        db.ExecuteScalarAsync<long>(
            """
            SELECT COUNT(*) FROM gift_code_redemptions r
            JOIN gift_codes c ON c.id = r.code_id JOIN gift_code_players p ON p.governor_id = r.governor_id
            WHERE r.status = 'queued' AND p.paused = FALSE AND c.status = 'active' AND (c.expires_utc IS NULL OR c.expires_utc > @now)
            """,
            new { now = Now },
            ct
        );

    private sealed class ResultRow
    {
        public long CodeId { get; set; }
        public string Code { get; set; } = "";
        public string GovernorId { get; set; } = "";
        public string Status { get; set; } = "";
        public int Attempts { get; set; }
        public string? LastMessage { get; set; }
        public DateTime UpdatedUtc { get; set; }
    }

    /// <summary>One player's result for every code on the list (codes without a row yet are left out).</summary>
    public async Task<IReadOnlyList<RedemptionRow>> ResultsForAsync(string governorId, CancellationToken ct = default) => (
            await db.QueryAsync<ResultRow>(
                """
                SELECT r.code_id AS CodeId, c.code AS Code, r.governor_id AS GovernorId, r.status AS Status, r.attempts AS Attempts,
                    r.last_message AS LastMessage, r.updated_utc AS UpdatedUtc
                FROM gift_code_redemptions r JOIN gift_codes c ON c.id = r.code_id
                WHERE r.governor_id = @governorId
                """,
                new { governorId },
                ct: ct
            )
        ).Select(r => new RedemptionRow(r.CodeId, r.Code, r.GovernorId, r.Status, r.Attempts, r.LastMessage, DateTime.SpecifyKind(r.UpdatedUtc, DateTimeKind.Utc))).ToList();

    /// <summary>One player's result for the given codes only (a page of the list). Empty ids read nothing.</summary>
    public async Task<IReadOnlyList<RedemptionRow>> ResultsForAsync(
        string governorId,
        IReadOnlyCollection<long> codeIds,
        CancellationToken ct = default
    )
    {
        if (codeIds.Count == 0)
            return [];
        var rows = await db.QueryAsync<ResultRow>(
            """
            SELECT r.code_id AS CodeId, c.code AS Code, r.governor_id AS GovernorId, r.status AS Status, r.attempts AS Attempts,
                r.last_message AS LastMessage, r.updated_utc AS UpdatedUtc
            FROM gift_code_redemptions r JOIN gift_codes c ON c.id = r.code_id
            WHERE r.governor_id = @governorId AND r.code_id IN @codeIds
            """,
            new { governorId, codeIds = codeIds.ToArray() },
            ct: ct
        );
        return rows.Select(r => new RedemptionRow(
                r.CodeId,
                r.Code,
                r.GovernorId,
                r.Status,
                r.Attempts,
                r.LastMessage,
                DateTime.SpecifyKind(r.UpdatedUtc, DateTimeKind.Utc)
            ))
            .ToList();
    }

    private sealed class ReceiptRow
    {
        public long CodeId { get; set; }
        public string Code { get; set; } = "";
        public string Status { get; set; } = "";
        public DateTime AtUtc { get; set; }
    }

    /// <summary>
    /// What the auto-redeem queue did for one player since <paramref name="sinceUtc"/>, newest first: successes, and (when
    /// <paramref name="includeAttention"/>) the results that need the player. A button press or Claim all is never a receipt.
    /// </summary>
    public async Task<IReadOnlyList<GiftReceipt>> ReceiptsAsync(string governorId, DateTime sinceUtc, int limit, bool includeAttention, CancellationToken ct = default) =>
        (
            await db.QueryAsync<ReceiptRow>(
                """
                SELECT r.code_id AS CodeId, c.code AS Code, r.status AS Status,
                    IF(r.status = 'success', COALESCE(r.redeemed_utc, r.updated_utc), r.updated_utc) AS AtUtc
                FROM gift_code_redemptions r JOIN gift_codes c ON c.id = r.code_id
                WHERE r.governor_id = @governorId AND r.via = 'queue'
                  AND ((r.status = 'success' AND COALESCE(r.redeemed_utc, r.updated_utc) >= @since)
                       OR (@attention AND r.status IN ('manual','invalid_id','rejected') AND r.updated_utc >= @since))
                ORDER BY AtUtc DESC, r.code_id DESC
                LIMIT @limit
                """,
                new
                {
                    governorId,
                    since = sinceUtc,
                    attention = includeAttention,
                    limit = Math.Clamp(limit, 1, 50),
                },
                ct: ct
            )
        ).Select(r => new GiftReceipt(r.CodeId, r.Code, r.Status, DateTime.SpecifyKind(r.AtUtc, DateTimeKind.Utc))).ToList();

    private sealed class ClaimRow
    {
        public long Claimed { get; set; }
        public long Total { get; set; }
    }

    /// <summary>
    /// How many active codes this player has claimed (a success or "already redeemed" answer), out of all active codes.
    /// "Active" is the public list's definition: status active and not past its expiry.
    /// </summary>
    public async Task<(long Claimed, long Total)> ClaimProgressAsync(string governorId, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<ClaimRow>(
            """
            SELECT
                (SELECT COUNT(*) FROM gift_code_redemptions r JOIN gift_codes c ON c.id = r.code_id
                    WHERE r.governor_id = @governorId AND r.status IN ('success','already')
                    AND c.status = 'active' AND (c.expires_utc IS NULL OR c.expires_utc > @now)) AS Claimed,
                (SELECT COUNT(*) FROM gift_codes WHERE status = 'active' AND (expires_utc IS NULL OR expires_utc > @now)) AS Total
            """,
            new { governorId, now = time.GetUtcNow().UtcDateTime },
            ct: ct
        );
        return (row?.Claimed ?? 0, row?.Total ?? 0);
    }
}
