using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;

namespace Kingshot_Utils.Jobs;

/// <summary>What a background job last reported. "Stalled" is not here: it is worked out when the row is read.</summary>
public enum JobState
{
    Running,
    Idle,
    Paused,
    Off,
    Failed,
}

/// <summary>The jobs the Overview reports on, in the order it lists them.</summary>
public static class JobNames
{
    public const string Crawler = "crawler";
    public const string RosterSync = "roster-sync";
    public const string GiftRedeem = "gift-redeem";
    public const string GiftCodes = "gift-codes";
    public const string SearchRebuild = "search-rebuild";
    public const string ChangeDetection = "change-detection";
    public const string ScheduleMapping = "schedule-mapping";
    public const string Transfers = "transfers";

    public static readonly IReadOnlyList<string> All = [Crawler, RosterSync, GiftRedeem, GiftCodes, SearchRebuild, ChangeDetection, ScheduleMapping, Transfers];

    /// <summary>Jobs that only run when the owner starts them: they have no schedule and are never "stalled" while idle.</summary>
    public static bool IsOnDemand(string job) => job == SearchRebuild;
}

public sealed record JobStatusRow(
    string Job,
    JobState State,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? LastSuccessUtc,
    string? LastError,
    DateTimeOffset? LastErrorUtc,
    DateTimeOffset? NextRunUtc,
    long? Backlog,
    DateTimeOffset UpdatedUtc
)
{
    /// <summary>A job that says it is running or idle but has not reported for longer than <paramref name="stall"/>.</summary>
    public bool IsStalled(DateTimeOffset now, TimeSpan stall) => State is JobState.Running or JobState.Idle && now - UpdatedUtc > stall;
}

/// <summary>
/// One row per background job in the shared <c>job_status</c> table, so any app node can show what the node holding the
/// job lock is doing. Every write is one cheap upsert that never throws into the job: a failure is logged and dropped.
/// </summary>
public sealed partial class JobStatus(IMySqlDb db, TimeProvider time, ILogger<JobStatus>? logger = null)
{
    public const int MaxErrorLength = 500;

    private static readonly string Node = Truncate(Environment.MachineName, 100);

    [GeneratedRegex(@"(?i)\b(server|data source|host|user id|username|user|uid|pwd|database|initial catalog)\s*=\s*[^;\r\n]*;?")]
    private static partial Regex ConnectionPart();

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>The run began. The row stays Running until the run reports; a crash leaves it to show as stalled.</summary>
    public Task StartedAsync(string job, CancellationToken ct = default) =>
        WriteAsync(
            job,
            """
            INSERT INTO job_status (job, state, started_utc, node, updated_utc)
            VALUES (@job, 'Running', @now, @node, @now)
            ON DUPLICATE KEY UPDATE state = 'Running', started_utc = @now, node = @node, updated_utc = @now
            """,
            new
            {
                job,
                now = Now,
                node = Node,
            },
            ct
        );

    /// <summary>
    /// The run finished well: Idle, last success now, any earlier error cleared. A pause the owner made while the run was in
    /// flight stays Paused (a run that really starts again replaces it through <see cref="StartedAsync"/>).
    /// </summary>
    public Task SucceededAsync(string job, DateTimeOffset? next, long? backlog, CancellationToken ct = default) =>
        WriteAsync(
            job,
            """
            INSERT INTO job_status (job, state, last_success_utc, next_run_utc, backlog, node, updated_utc)
            VALUES (@job, 'Idle', @now, @next, @backlog, @node, @now)
            ON DUPLICATE KEY UPDATE state = IF(state = 'Paused', 'Paused', 'Idle'), last_success_utc = @now, last_error = NULL, last_error_utc = NULL,
                next_run_utc = @next, backlog = @backlog, node = @node, updated_utc = @now
            """,
            new
            {
                job,
                now = Now,
                node = Node,
                next = next?.UtcDateTime,
                backlog,
            },
            ct
        );

    /// <summary>The run failed. The text is redacted and capped; the last success stays as it was. An owner pause made mid-run stays Paused.</summary>
    public Task FailedAsync(string job, Exception error, DateTimeOffset? next, CancellationToken ct = default) =>
        FailedAsync(job, error.Message, next, ct);

    public Task FailedAsync(string job, string? error, DateTimeOffset? next, CancellationToken ct = default) =>
        WriteAsync(
            job,
            """
            INSERT INTO job_status (job, state, last_error, last_error_utc, next_run_utc, node, updated_utc)
            VALUES (@job, 'Failed', @error, @now, @next, @node, @now)
            ON DUPLICATE KEY UPDATE state = IF(state = 'Paused', 'Paused', 'Failed'), last_error = @error, last_error_utc = @now,
                next_run_utc = @next, node = @node, updated_utc = @now
            """,
            new
            {
                job,
                now = Now,
                node = Node,
                error = Clean(error),
                next = next?.UtcDateTime,
            },
            ct
        );

    /// <summary>Records Paused, Off or Idle (and a heartbeat for a job with nothing to do), keeping the last success and error.</summary>
    public Task SetStateAsync(string job, JobState state, DateTimeOffset? next, long? backlog, CancellationToken ct = default) =>
        WriteAsync(
            job,
            """
            INSERT INTO job_status (job, state, next_run_utc, backlog, node, updated_utc)
            VALUES (@job, @state, @next, @backlog, @node, @now)
            ON DUPLICATE KEY UPDATE state = @state, next_run_utc = @next, backlog = @backlog, node = @node, updated_utc = @now
            """,
            new
            {
                job,
                now = Now,
                node = Node,
                state = state.ToString(),
                next = next?.UtcDateTime,
                backlog,
            },
            ct
        );

    /// <summary>
    /// A quiet wake-up with nothing to run: refreshes the updated time, next run and backlog, and turns the state to Idle
    /// (from Running, Paused or Off) but never replaces Failed, which stays until a run succeeds. Last success and error are kept.
    /// </summary>
    public Task HeartbeatAsync(string job, DateTimeOffset? next, long? backlog, CancellationToken ct = default) =>
        WriteAsync(
            job,
            """
            INSERT INTO job_status (job, state, next_run_utc, backlog, node, updated_utc)
            VALUES (@job, 'Idle', @next, @backlog, @node, @now)
            ON DUPLICATE KEY UPDATE state = IF(state = 'Failed', 'Failed', 'Idle'),
                next_run_utc = @next, backlog = @backlog, node = @node, updated_utc = @now
            """,
            new
            {
                job,
                now = Now,
                node = Node,
                next = next?.UtcDateTime,
                backlog,
            },
            ct
        );

    /// <summary>
    /// A job whose switch is off: records Off, but keeps Paused when the owner paused it from the panel (that is the only thing
    /// that writes Paused for these jobs), so "Paused (owner)" never shows for a job the owner did not pause. One statement.
    /// </summary>
    public Task SetOffUnlessPausedAsync(string job, CancellationToken ct = default) =>
        WriteAsync(
            job,
            """
            INSERT INTO job_status (job, state, node, updated_utc)
            VALUES (@job, 'Off', @node, @now)
            ON DUPLICATE KEY UPDATE state = IF(state = 'Paused', 'Paused', 'Off'), next_run_utc = NULL, backlog = NULL,
                node = @node, updated_utc = @now
            """,
            new
            {
                job,
                now = Now,
                node = Node,
            },
            ct
        );

    /// <summary>Idle (or another state) with a short note kept as the last message, for example "Stopped by the owner". A later success clears it.</summary>
    public Task SetStateAsync(
        string job,
        JobState state,
        DateTimeOffset? next,
        long? backlog,
        string note,
        CancellationToken ct = default
    ) =>
        WriteAsync(
            job,
            """
            INSERT INTO job_status (job, state, last_error, last_error_utc, next_run_utc, backlog, node, updated_utc)
            VALUES (@job, @state, @error, @now, @next, @backlog, @node, @now)
            ON DUPLICATE KEY UPDATE state = @state, last_error = @error, last_error_utc = @now,
                next_run_utc = @next, backlog = @backlog, node = @node, updated_utc = @now
            """,
            new
            {
                job,
                now = Now,
                node = Node,
                state = state.ToString(),
                error = Clean(note),
                next = next?.UtcDateTime,
                backlog,
            },
            ct
        );

    /// <summary>The state a job last reported, or null when it never reported. Throws when the database does.</summary>
    public async Task<JobState?> StateOfAsync(string job, CancellationToken ct = default) =>
        await db.QuerySingleOrDefaultAsync<string>("SELECT state FROM job_status WHERE job = @job", new { job }, ct: ct) is { } state
        && Enum.TryParse<JobState>(state, out var parsed)
            ? parsed
            : null;

    /// <summary>Every job that has ever reported. Throws when the database does, so the Overview can say it could not check.</summary>
    public async Task<IReadOnlyList<JobStatusRow>> AllAsync(CancellationToken ct = default) => (
            await db.QueryAsync<Row>(
                """
                SELECT job AS Job, state AS State, started_utc AS StartedUtc, last_success_utc AS LastSuccessUtc,
                       last_error AS LastError, last_error_utc AS LastErrorUtc, next_run_utc AS NextRunUtc,
                       backlog AS Backlog, updated_utc AS UpdatedUtc
                FROM job_status ORDER BY job
                """,
                ct: ct
            )
        )
            .Select(r => new JobStatusRow(
                r.Job,
                Enum.TryParse<JobState>(r.State, out var state) ? state : JobState.Idle,
                AsUtc(r.StartedUtc),
                AsUtc(r.LastSuccessUtc),
                r.LastError,
                AsUtc(r.LastErrorUtc),
                AsUtc(r.NextRunUtc),
                r.Backlog,
                AsUtc(r.UpdatedUtc) ?? DateTimeOffset.MinValue
            ))
            .ToList();

    /// <summary>Redacted (keys, tokens, connection strings) and cut to <see cref="MaxErrorLength"/> characters.</summary>
    public static string? Clean(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
            return null;
        var text = ConnectionPart().Replace(Redact.Text(error.Trim()), "");
        return Truncate(text.Trim(), MaxErrorLength);
    }

    private async Task WriteAsync(string job, string sql, object parameters, CancellationToken ct)
    {
        try
        {
            await db.ExecuteAsync(sql, parameters, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The site is stopping; there is nothing to report to.
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Saving the status of job {Job} failed", job);
        }
    }

    private static DateTimeOffset? AsUtc(DateTime? value) =>
        value is { } timestamp ? new DateTimeOffset(DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)) : null;

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];

    private sealed class Row
    {
        public string Job { get; set; } = "";
        public string State { get; set; } = "";
        public DateTime? StartedUtc { get; set; }
        public DateTime? LastSuccessUtc { get; set; }
        public string? LastError { get; set; }
        public DateTime? LastErrorUtc { get; set; }
        public DateTime? NextRunUtc { get; set; }
        public long? Backlog { get; set; }
        public DateTime UpdatedUtc { get; set; }
    }
}
