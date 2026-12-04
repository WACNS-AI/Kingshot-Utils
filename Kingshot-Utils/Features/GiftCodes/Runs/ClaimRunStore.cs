using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Home;
using MySqlConnector;

namespace Kingshot_Utils.Features.GiftCodes.Runs;

/// <summary>One code in a claim run. <see cref="Result"/> is null while it waits, then a <c>RedeemOutcome</c> name or <c>Skipped</c>.</summary>
public sealed record ClaimRunCode(int Position, long CodeId, string Code, string? Result);

/// <summary>One "Claim all" or "Redeem now" press: its state and the per-code results so far.</summary>
public sealed record ClaimRun(
    long Id,
    long UserId,
    string GovernorId,
    string Status,
    ClaimStop Stop,
    bool Capped,
    DateTimeOffset StartedUtc,
    DateTimeOffset? FinishedUtc,
    IReadOnlyList<ClaimRunCode> Codes
)
{
    public const string Skipped = "Skipped";

    /// <summary>Still queued or running: the user may not start another.</summary>
    public bool Active => Status is "queued" or "running";

    /// <summary>
    /// The counts "Claim all" has always shown: <c>Success</c> is redeemed, <c>AlreadyRedeemed</c> is already, every other
    /// result except <c>Skipped</c> needs attention; waiting codes count for nothing. The stop is <see cref="ClaimStop.CapReached"/>
    /// when more codes were due than the cap allowed and nothing else stopped the run; an interrupted run never reports it
    /// (it did not stop at the cap, it was cut off).
    /// </summary>
    public ClaimAllResult Totals
    {
        get
        {
            int redeemed = 0,
                already = 0,
                attention = 0;
            foreach (var c in Codes)
            {
                switch (c.Result)
                {
                    case null:
                    case Skipped:
                        break;
                    case "Success":
                        redeemed++;
                        break;
                    case "AlreadyRedeemed":
                        already++;
                        break;
                    default:
                        attention++;
                        break;
                }
            }

            return new ClaimAllResult(redeemed, already, attention, Stop == ClaimStop.None && Capped && Status != "interrupted" ? ClaimStop.CapReached : Stop);
        }
    }
}

/// <summary>
/// The stored claim runs. One run per user at a time is enforced by the unique <c>active_user_id</c> column, which is the
/// user's id while the run is queued or running and NULL afterwards, so two racing presses cannot both start a run.
/// Every active run carries a lease that the node processing it keeps extending; only a run whose lease has passed is
/// interrupted, so a node starting up never touches a healthy node's runs.
/// </summary>
public class ClaimRunStore(IMySqlDb db, TimeProvider time)
{
    /// <summary>Finished runs deleted per <see cref="PruneAsync"/> call, so a big clean-up never holds locks for long.</summary>
    public const int PruneBatch = 500;

    // How long a run stays owned after its node last said so; internal liveness timing, not a limit an owner tunes.
    public static readonly TimeSpan LeaseFor = TimeSpan.FromMinutes(2);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class RunRow
    {
        public long Id { get; set; }
        public long UserId { get; set; }
        public string GovernorId { get; set; } = "";
        public string Status { get; set; } = "";
        public string StopReason { get; set; } = "";
        public bool Capped { get; set; }
        public DateTime StartedUtc { get; set; }
        public DateTime? FinishedUtc { get; set; }
    }

    private sealed class CodeRow
    {
        public int Position { get; set; }
        public long CodeId { get; set; }
        public string Code { get; set; } = "";
        public string? Result { get; set; }
    }

    private const string RunColumns =
        "id AS Id, user_id AS UserId, governor_id AS GovernorId, CAST(status AS CHAR) AS Status, stop_reason AS StopReason, capped AS Capped, started_utc AS StartedUtc, finished_utc AS FinishedUtc";

    /// <summary>
    /// Records a queued run for <paramref name="userId"/> with its <paramref name="codes"/> in order, in one transaction.
    /// Returns its id, or null when the user already has an active run (the unique key refused it). Any other database
    /// error propagates.
    /// </summary>
    public async Task<long?> TryStartAsync(
        long userId,
        string governorId,
        IReadOnlyList<(long Id, string Code)> codes,
        bool capped,
        CancellationToken ct
    )
    {
        long? runId = null;
        await db.InTransactionAsync(
            async (conn, tx) =>
            {
                runId = null; // the whole delegate is retried on a deadlock
                try
                {
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            """
                            INSERT INTO claim_runs (user_id, active_user_id, governor_id, status, stop_reason, capped, started_utc, lease_until_utc)
                            VALUES (@userId, @userId, @governorId, 'queued', 'None', @capped, @now, @lease)
                            """,
                            new
                            {
                                userId,
                                governorId,
                                capped,
                                now = Now,
                                lease = Now + LeaseFor,
                            },
                            tx,
                            cancellationToken: ct
                        )
                    );
                }
                catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
                {
                    return; // only this insert can hit a duplicate: the user's active run
                }

                var id = await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition("SELECT LAST_INSERT_ID()", transaction: tx, cancellationToken: ct)
                );
                if (codes.Count > 0)
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            "INSERT INTO claim_run_codes (run_id, position, code_id, code) VALUES (@runId, @position, @codeId, @code)",
                            codes
                                .Select(
                                    (c, i) =>
                                        new
                                        {
                                            runId = id,
                                            position = i,
                                            codeId = c.Id,
                                            code = c.Code,
                                        }
                                )
                                .ToList(),
                            tx,
                            cancellationToken: ct
                        )
                    );
                runId = id;
            },
            ct
        );
        return runId;
    }

    public async Task<ClaimRun?> GetAsync(long runId, CancellationToken ct)
    {
        var row = await db.QuerySingleOrDefaultAsync<RunRow>(
            $"SELECT {RunColumns} FROM claim_runs WHERE id = @runId",
            new { runId },
            ct: ct
        );
        return row is null ? null : await WithCodesAsync(row, ct);
    }

    /// <summary>The user's newest run, finished or not.</summary>
    public async Task<ClaimRun?> LatestAsync(long userId, CancellationToken ct)
    {
        var row = await db.QuerySingleOrDefaultAsync<RunRow>(
            $"SELECT {RunColumns} FROM claim_runs WHERE user_id = @userId ORDER BY id DESC LIMIT 1",
            new { userId },
            ct: ct
        );
        return row is null ? null : await WithCodesAsync(row, ct);
    }

    private async Task<ClaimRun> WithCodesAsync(RunRow row, CancellationToken ct)
    {
        var codes = await db.QueryAsync<CodeRow>(
            "SELECT position AS Position, code_id AS CodeId, code AS Code, result AS Result FROM claim_run_codes WHERE run_id = @id ORDER BY position",
            new { id = row.Id },
            ct: ct
        );
        return new ClaimRun(
            row.Id,
            row.UserId,
            row.GovernorId,
            row.Status,
            Enum.TryParse<ClaimStop>(row.StopReason, out var stop) ? stop : ClaimStop.None,
            row.Capped,
            new DateTimeOffset(DateTime.SpecifyKind(row.StartedUtc, DateTimeKind.Utc)),
            row.FinishedUtc is { } f ? new DateTimeOffset(DateTime.SpecifyKind(f, DateTimeKind.Utc)) : null,
            codes.Select(c => new ClaimRunCode(c.Position, c.CodeId, c.Code, c.Result)).ToList()
        );
    }

    /// <summary>Marks a queued run running and extends its lease. False when the run is no longer active (interrupted underneath the caller).</summary>
    public async Task<bool> MarkRunningAsync(long runId, CancellationToken ct) =>
        await db.ExecuteAsync(
            "UPDATE claim_runs SET status = 'running', lease_until_utc = @lease WHERE id = @runId AND status IN ('queued','running')",
            new { runId, lease = Now + LeaseFor },
            ct
        ) > 0;

    /// <summary>Extends one run's lease. False when the run is no longer active: someone interrupted it, and the caller must stop.</summary>
    public async Task<bool> ExtendLeaseAsync(long runId, CancellationToken ct) => await ExtendLeasesAsync([runId], ct) > 0;

    /// <summary>Extends the lease of each of these runs that is still active; returns how many were.</summary>
    public Task<int> ExtendLeasesAsync(IReadOnlyCollection<long> runIds, CancellationToken ct) =>
        runIds.Count == 0
            ? Task.FromResult(0)
            : db.ExecuteAsync(
                "UPDATE claim_runs SET lease_until_utc = @lease WHERE id IN @runIds AND status IN ('queued','running')",
                new { runIds, lease = Now + LeaseFor },
                ct
            );

    /// <summary>Writes one code's result. False when the run is no longer active (nothing is written to an interrupted run).</summary>
    public virtual async Task<bool> SetResultAsync(long runId, int position, string result, CancellationToken ct) =>
        await db.ExecuteAsync(
            """
            UPDATE claim_run_codes c JOIN claim_runs r ON r.id = c.run_id
            SET c.result = @result, c.updated_utc = @now
            WHERE c.run_id = @runId AND c.position = @position AND r.status IN ('queued','running')
            """,
            new
            {
                runId,
                position,
                result,
                now = Now,
            },
            ct
        ) > 0;

    /// <summary>Ends the run as done: still-waiting codes become <c>Skipped</c> and the user may start another run. Does nothing to a run that is no longer active.</summary>
    public virtual Task FinishAsync(long runId, ClaimStop stop, CancellationToken ct) =>
        db.InTransactionAsync(
            async (conn, tx) =>
            {
                var now = Now;
                var ended = await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE claim_runs SET status = 'done', stop_reason = @stop, finished_utc = @now, active_user_id = NULL WHERE id = @runId AND status IN ('queued','running')",
                        new
                        {
                            runId,
                            stop = stop.ToString(),
                            now,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
                if (ended == 0)
                    return;
                await conn.ExecuteAsync(
                    new CommandDefinition(
                        "UPDATE claim_run_codes SET result = @skipped, updated_utc = @now WHERE run_id = @runId AND result IS NULL",
                        new
                        {
                            runId,
                            skipped = ClaimRun.Skipped,
                            now,
                        },
                        tx,
                        cancellationToken: ct
                    )
                );
            },
            ct
        );

    /// <summary>
    /// Marks every queued or running run whose lease has passed interrupted and frees its user: its node has gone. A run on a
    /// healthy node keeps extending its lease, so it is left alone. <paramref name="except"/> are runs the caller itself holds
    /// (it knows they are not abandoned, whatever their lease says). Returns how many.
    /// </summary>
    public Task<int> InterruptExpiredAsync(CancellationToken ct, IReadOnlyCollection<long>? except = null) =>
        db.ExecuteAsync(
            "UPDATE claim_runs SET status = 'interrupted', active_user_id = NULL, finished_utc = @now WHERE status IN ('queued','running') AND lease_until_utc < @now"
                + (except is { Count: > 0 } ? " AND id NOT IN @except" : ""),
            new { now = Now, except },
            ct
        );

    /// <summary>Deletes up to <see cref="PruneBatch"/> finished runs older than <paramref name="keepDays"/> days (their codes go with them). Returns how many.</summary>
    public Task<int> PruneAsync(int keepDays, CancellationToken ct) =>
        db.ExecuteAsync(
            "DELETE FROM claim_runs WHERE finished_utc IS NOT NULL AND finished_utc < @cutoff ORDER BY finished_utc LIMIT 500",
            new { cutoff = Now.AddDays(-keepDays) },
            ct
        );
}
