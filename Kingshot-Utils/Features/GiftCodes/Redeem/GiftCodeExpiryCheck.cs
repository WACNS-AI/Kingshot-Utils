using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>The registered ID the expiry check redeems codes for, with the kingdom the game's service needs.</summary>
public sealed record ExpiryCheckPlayer(string GovernorId, int Kid);

/// <summary>What one expiry run did. <see cref="StoppedBy"/> says why it ended early (null when it checked every due code).</summary>
public sealed record ExpiryCheckRun(int Checked, int Expired, string? StoppedBy);

/// <summary>
/// Keeps the code list honest when sources give no expiry date: every <see cref="SiteSettings.GiftCodeExpiryCheckHours"/>
/// each listed code is redeemed for the check player over the auto-redeem connections (same pacing, same cool-downs).
/// When the game says the code is unusable for everyone (expired, unknown, out of claims) the code is marked expired;
/// a success or "already claimed" leaves it listed and counts as that player's redemption. The check relies on the
/// service judging the code before the player, so a code the check player already claimed still answers "expired".
/// </summary>
public sealed class GiftCodeExpiryCheck(
    IMySqlDb db,
    IGiftCodeRedeemer redeemer,
    IRedeemExits exits,
    GiftRedeemService redeem,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<GiftCodeExpiryCheck>? logger = null
)
{
    /// <summary>Codes one run asks about; the rest wait for the next minute's run.</summary>
    public const int MaxPerRun = 10;

    public const int MaxNote = 200;

    public const string StoppedNoPlayer = "no-player";
    public const string StoppedNoExit = "no-exit";
    public const string StoppedRateLimited = "rate-limited";
    public const string StoppedPlayerRefused = "player-refused";
    public const string StoppedCaptcha = "captcha";
    public const string StoppedPaused = "paused";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class DueRow
    {
        public long Id { get; set; }
        public string Code { get; set; } = "";
    }

    private sealed class PlayerRow
    {
        public string GovernorId { get; set; } = "";
        public int Kid { get; set; }
    }

    /// <summary>
    /// The owner's chosen ID when it is registered and its kingdom known (paused or not: the owner picked it), else the
    /// earliest registered ID that is not paused. Null when there is none.
    /// </summary>
    public async Task<ExpiryCheckPlayer?> PlayerAsync(SiteSettings s, CancellationToken ct = default)
    {
        var row = s.GiftCodeExpiryCheckPlayer is { Length: > 0 } chosen
            ? await db.QuerySingleOrDefaultAsync<PlayerRow>(
                    "SELECT governor_id AS GovernorId, kid AS Kid FROM gift_code_players WHERE governor_id = @chosen AND kid IS NOT NULL",
                    new { chosen },
                    ct: ct
                )
                .ConfigureAwait(false)
            : await db.QuerySingleOrDefaultAsync<PlayerRow>(
                    """
                    SELECT governor_id AS GovernorId, kid AS Kid FROM gift_code_players
                    WHERE paused = FALSE AND kid IS NOT NULL ORDER BY created_utc, governor_id LIMIT 1
                    """,
                    null,
                    ct: ct
                )
                .ConfigureAwait(false);
        return row is null ? null : new ExpiryCheckPlayer(row.GovernorId, row.Kid);
    }

    /// <summary>Listed codes not asked about within the interval, never-asked first.</summary>
    public async Task<IReadOnlyList<(long Id, string Code)>> DueAsync(SiteSettings s, int limit, CancellationToken ct = default)
    {
        var now = Now;
        var rows = await db.QueryAsync<DueRow>(
                """
                SELECT id AS Id, code AS Code FROM gift_codes
                WHERE status = 'active' AND (expires_utc IS NULL OR expires_utc > @now)
                  AND (expiry_checked_utc IS NULL OR expiry_checked_utc <= @before)
                ORDER BY expiry_checked_utc IS NOT NULL, expiry_checked_utc, id
                LIMIT @limit
                """,
                new
                {
                    now,
                    before = now - Interval(s),
                    limit,
                },
                ct: ct
            )
            .ConfigureAwait(false);
        return rows.Select(r => (r.Id, r.Code)).ToList();
    }

    /// <summary>The "check expiry now" button: every listed code is due again, so the next runs ask about all of them.</summary>
    public Task<int> RecheckAllAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE gift_codes SET expiry_checked_utc = NULL WHERE status = 'active' AND expiry_checked_utc IS NOT NULL",
            null,
            ct
        );

    /// <summary>Asks the game about up to <see cref="MaxPerRun"/> due codes, one exit turn each.</summary>
    public async Task<ExpiryCheckRun> RunAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var due = await DueAsync(s, MaxPerRun, ct).ConfigureAwait(false);
        if (due.Count == 0)
            return new ExpiryCheckRun(0, 0, null);
        if (await PlayerAsync(s, ct).ConfigureAwait(false) is not { } player)
            return new ExpiryCheckRun(0, 0, StoppedNoPlayer);

        int asked = 0,
            expired = 0;
        foreach (var (id, code) in due)
        {
            if (await exits.NextAsync(s, ct).ConfigureAwait(false) is not { } exit)
                return new ExpiryCheckRun(asked, expired, StoppedNoExit);
            try
            {
                // Asked after the wait for an exit and before every request: auto-redeem (a captcha, a rate limit) or the
                // owner may have paused redemption since this run started, and the pause covers these calls too.
                if ((await redeem.StateAsync(ct).ConfigureAwait(false)).IsPaused(Now))
                    return new ExpiryCheckRun(asked, expired, StoppedPaused);

                RedeemAnswer answer;
                var started = time.GetTimestamp();
                try
                {
                    answer = await redeemer.RedeemAsync(player.GovernorId, player.Kid, code, exit, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    logger?.LogWarning(ex, "The expiry check of a gift code failed unexpectedly");
                    answer = new RedeemAnswer(RedeemOutcome.Failed, "Unexpected error");
                }

                exits.Record(exit, answer, time.GetElapsedTime(started));
                if (answer.Outcome == RedeemOutcome.RateLimited || answer.ExitProblem)
                {
                    // Not an answer about the code: this exit waits, and the code stays due for the next run.
                    exits.CoolDown(exit, s);
                    return new ExpiryCheckRun(asked, expired, StoppedRateLimited);
                }

                asked++;
                var note = Note(answer);
                switch (answer.Outcome)
                {
                    case RedeemOutcome.CodeDead:
                        if (await MarkExpiredAsync(id, note, ct).ConfigureAwait(false))
                        {
                            expired++;
                            logger?.LogInformation("Gift code {Code} expired: the game answered {Answer}", code, answer.Message);
                        }

                        break;
                    case RedeemOutcome.Success or RedeemOutcome.AlreadyRedeemed:
                        await MarkCheckedAsync(id, note, ct).ConfigureAwait(false);
                        await RecordClaimAsync(id, player.GovernorId, answer, ct).ConfigureAwait(false);
                        break;
                    case RedeemOutcome.InvalidId:
                        // Every code would be refused the same way: the owner needs to choose another ID.
                        await MarkCheckedAsync(id, note, ct).ConfigureAwait(false);
                        return new ExpiryCheckRun(asked, expired, StoppedPlayerRefused);
                    case RedeemOutcome.NeedsManual:
                        await MarkCheckedAsync(id, note, ct).ConfigureAwait(false);
                        return new ExpiryCheckRun(asked, expired, StoppedCaptcha);
                    default:
                        // Refused for this player only, or no usable answer: the code stays listed and is asked again next interval.
                        await MarkCheckedAsync(id, note, ct).ConfigureAwait(false);
                        break;
                }
            }
            finally
            {
                exits.Release(exit);
            }
        }

        return new ExpiryCheckRun(asked, expired, null);
    }

    private static TimeSpan Interval(SiteSettings s) => TimeSpan.FromHours(Math.Clamp(s.GiftCodeExpiryCheckHours, 1, 168));

    private static string Note(RedeemAnswer answer)
    {
        var text = answer.Message is { Length: > 0 } m ? $"{answer.Outcome}: {m}" : answer.Outcome.ToString();
        return text.Length <= MaxNote ? text : text[..MaxNote];
    }

    private async Task<bool> MarkExpiredAsync(long id, string note, CancellationToken ct) =>
        await db.ExecuteAsync(
                """
                UPDATE gift_codes SET status = 'expired', ended_utc = @now, expiry_checked_utc = @now, expiry_check_note = @note
                WHERE id = @id AND status = 'active'
                """,
                new
                {
                    now = Now,
                    note,
                    id,
                },
                ct
            )
            .ConfigureAwait(false) > 0;

    private Task MarkCheckedAsync(long id, string note, CancellationToken ct) =>
        db.ExecuteAsync(
            "UPDATE gift_codes SET expiry_checked_utc = @now, expiry_check_note = @note WHERE id = @id",
            new
            {
                now = Now,
                note,
                id,
            },
            ct
        );

    /// <summary>The check player now has the code: auto-redeem does not send it again and the claim counts.</summary>
    private Task RecordClaimAsync(long codeId, string governorId, RedeemAnswer answer, CancellationToken ct) =>
        db.ExecuteAsync(
            """
            INSERT INTO gift_code_redemptions (code_id, governor_id, status, attempts, next_attempt_utc, last_message, updated_utc, via, redeemed_utc)
            VALUES (@codeId, @governorId, @status, 1, @now, @message, @now, 'owner', IF(@status = 'success', @now, NULL)) AS new
            ON DUPLICATE KEY UPDATE
                via = IF(gift_code_redemptions.status = 'success', gift_code_redemptions.via, 'owner'),
                redeemed_utc = IF(gift_code_redemptions.status = 'success', gift_code_redemptions.redeemed_utc, new.redeemed_utc),
                status = IF(gift_code_redemptions.status = 'success', 'success', new.status),
                attempts = gift_code_redemptions.attempts + 1,
                last_message = new.last_message,
                updated_utc = new.updated_utc
            """,
            new
            {
                codeId,
                governorId,
                status = answer.Outcome == RedeemOutcome.Success ? "success" : "already",
                now = Now,
                message = answer.Message is { Length: > MaxNote } m ? m[..MaxNote] : answer.Message,
            },
            ct
        );
}

/// <summary>
/// Runs <see cref="GiftCodeExpiryCheck"/> once a minute on the node holding the job lock, while the check is on and
/// auto-redeem is not paused (a captcha or a rate limit pauses both).
/// </summary>
public sealed class GiftCodeExpiryJob(
    GiftCodeExpiryCheck check,
    GiftRedeemService redeem,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<GiftCodeExpiryJob>? logger = null,
    Jobs.IJobLeadership? leadership = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => RunLoopAsync(stoppingToken));

    private async Task RunLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Tick, time, stoppingToken).ConfigureAwait(false);
                await TickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The gift-code expiry check failed");
            }
        }
    }

    /// <summary>One wake-up. Null when the check did not run.</summary>
    internal async Task<ExpiryCheckRun?> TickAsync(CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return null;
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        if (!s.GiftCodeExpiryCheckEnabled || (await redeem.StateAsync(ct).ConfigureAwait(false)).IsPaused(time.GetUtcNow().UtcDateTime))
            return null;
        var run = await check.RunAsync(ct).ConfigureAwait(false);
        if (run.StoppedBy == GiftCodeExpiryCheck.StoppedCaptcha)
        {
            // As auto-redeem does: nothing more is sent until the owner resumes.
            await redeem.PauseAsync(GiftRedeemService.PauseCaptcha, null, ct).ConfigureAwait(false);
            logger?.LogWarning(
                "The gift-code service asked the expiry check for a captcha; auto-redeem is paused until the owner resumes it"
            );
        }
        else if (run.StoppedBy == GiftCodeExpiryCheck.StoppedPlayerRefused)
            logger?.LogWarning("The gift-code service refused the expiry check's player ID; choose another in Admin → Gift codes");

        return run;
    }
}
