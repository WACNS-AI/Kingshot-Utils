using System.Collections.Frozen;
using Dapper;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Search;
using MySqlConnector;

namespace Kingshot_Utils.Data.Reset;

public enum DataGroup
{
    GameData,
    Logs,
    GiftCodes,
    Events,
}

/// <summary>
/// Which tables each group empties, and which stay whatever the owner clears (members and their subscriptions, site
/// setup, privacy). A test fails when a table is in neither, so a new table cannot be forgotten.
/// </summary>
public static class DataGroups
{
    public static readonly IReadOnlyDictionary<DataGroup, string[]> Tables = new Dictionary<DataGroup, string[]>
    {
        [DataGroup.GameData] =
        [
            "stored_resources",
            "refresh_log",
            "resource_views",
            "crawl_queue",
            "crawl_state",
            "crawl_calls",
            "search_players",
            "search_alliances",
            "player_snapshots",
            "alliance_snapshots",
            "kingdom_snapshots",
            "insight_baselines",
            "change_events",
            "player_troops",
            "alliance_roster_days",
            "alliance_roster_complete",
            "kvk_matchups",
            "transfer_windows",
            "transfer_groups",
            "transfer_moves",
            "transfer_loads",
            "images",
            "search_rebuild_state",
        ],
        [DataGroup.Logs] = ["request_log", "error_log", "app_log", "audit_log", "api_calls", "quota_plan_days", "site_requests", "login_failures", "job_status", "notification_delivery", "notification_message"],
        [DataGroup.GiftCodes] = ["gift_codes", "gift_code_runs", "gift_code_redemptions", "gift_redeem_state", "claim_runs", "claim_run_codes"],
        [DataGroup.Events] = ["events", "event_signups", "event_lineup_slots", "bear_hunts", "bear_hunt_entries", "schedule_unmapped", "schedule_reminders_sent"],
    }.ToFrozenDictionary();

    public static readonly IReadOnlyList<string> Kept =
    [
        // Members and their subscriptions (auto-redeem sign-ups count as one)
        "users",
        "user_logins",
        "user_roles",
        "user_plans",
        "user_preference",
        "user_recent_search",
        "user_nav_seen",
        "user_home_visit",
        "view_as_sessions",
        "user_passwords",
        "password_links",
        "manager_switches",
        "governor_links",
        "governor_claims",
        "governor_verifications",
        "admin_queue_snoozes",
        "verification_checks",
        "verification_attempts",
        "verification_images",
        "user_locale",
        "gift_receipt_seen",
        "eligibility_rules",
        "notification_pref",
        "notification_user_settings",
        "notification_template",
        "push_subscription",
        "advisor_accounts",
        "watchlist",
        "user_targets",
        "user_target_groups",
        "target_alerts",
        "gift_code_players",
        // Site setup
        "site_settings",
        "app_settings",
        // Game data the owner curates (S2-7): a reset of fetched game data never touches it
        "game_tables",
        "game_rows",
        "game_row_history",
        "admin_credentials",
        "api_keys",
        "api_key_accounts",
        "auth_providers",
        "data_protection_keys",
        "feature_access",
        "feature_acceptance",
        "app_flags",
        "ip_blocks",
        "roles",
        "plans",
        "gift_code_sources",
        "alliance_accent",
        "event_types",
        "schedule_mappings",
        "changelog_entries",
        "feature_use", // the usage baseline of stage 1: a reset of the logs must not erase it
        "verdict_feedback_daily", // the Was-this-useful counters: a reset of the logs must not erase them
        "user_feedback", // members' notes to the owner
        // Privacy
        "player_removals",
        "player_removal_requests",
        // The wipe's own state
        "data_reset_state",
    ];

    /// <summary>Tables a migration seeds with a row the app needs; emptied, they get it back in the same step.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Seeds = new Dictionary<string, string>
    {
        ["gift_redeem_state"] = "INSERT INTO gift_redeem_state (id, updated_utc) VALUES (1, UTC_TIMESTAMP(6))",
        ["search_rebuild_state"] = "INSERT INTO search_rebuild_state (id, state) VALUES (1, 'Idle')",
    }.ToFrozenDictionary();
}

/// <param name="State">Idle, Running, Done or Failed.</param>
public sealed record DataResetStatus(
    string State,
    string[] Groups,
    int TablesDone,
    int TablesTotal,
    string? CurrentTable,
    DateTimeOffset? StartedUtc,
    DateTimeOffset? FinishedUtc,
    string? Error
);

/// <summary>
/// Empties chosen data groups in the background (TRUNCATE, one table at a time on one connection) with progress shared by
/// all nodes through <c>data_reset_state</c>. A wipe and a search rebuild never run together.
/// </summary>
public sealed class DataReset(
    IMySqlDb db,
    SearchRebuildJob rebuild,
    AuditLog audit,
    TimeProvider time,
    ILogger<DataReset>? logger = null,
    Kingshot_Utils.Features.History.HistoryStore? history = null
)
    : IHostedService,
        IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stopping = new();
    private Task _running = Task.CompletedTask;
    private bool _disposed;

    /// <summary>Test seam: awaited before each table is emptied.</summary>
    public Func<string, CancellationToken, Task>? BeforeTable { get; set; }

    /// <summary>The current (or last) local wipe.</summary>
    public Task Completion
    {
        get
        {
            lock (_gate)
                return _running;
        }
    }

    private sealed class StatusRow
    {
        public string State { get; set; } = "Idle";
        public string? GroupNames { get; set; }
        public int TablesDone { get; set; }
        public int TablesTotal { get; set; }
        public string? CurrentTable { get; set; }
        public DateTime? StartedUtc { get; set; }
        public DateTime? FinishedUtc { get; set; }
        public string? Error { get; set; }
    }

    public async Task<DataResetStatus> StatusAsync(CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<StatusRow>(
            """
            SELECT IF(state = 'Running' AND lease_until_utc <= UTC_TIMESTAMP(6), 'Failed', state) AS State,
                   group_names AS GroupNames, tables_done AS TablesDone, tables_total AS TablesTotal, current_table AS CurrentTable,
                   started_utc AS StartedUtc,
                   IF(state = 'Running' AND lease_until_utc <= UTC_TIMESTAMP(6), lease_until_utc, finished_utc) AS FinishedUtc,
                   IF(state = 'Running' AND lease_until_utc <= UTC_TIMESTAMP(6), 'Stopped: the wipe lease expired.', error) AS Error
            FROM data_reset_state WHERE id = 1
            """,
            ct: ct
        );
        if (row is null)
            return new DataResetStatus("Idle", [], 0, 0, null, null, null, null);
        return new DataResetStatus(
            row.State,
            (row.GroupNames ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries),
            row.TablesDone,
            row.TablesTotal,
            row.CurrentTable,
            Utc(row.StartedUtc),
            Utc(row.FinishedUtc),
            row.Error
        );
    }

    private static DateTimeOffset? Utc(DateTime? value) =>
        value is { } timestamp ? new DateTimeOffset(DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)) : null;

    public Task<bool> IsRunningAsync(CancellationToken ct = default) => IsRunningAsync(db, ct);

    /// <summary>True while some node holds a live wipe lease. Static so the search rebuild can ask without depending on this service.</summary>
    public static async Task<bool> IsRunningAsync(IMySqlDb db, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM data_reset_state WHERE id = 1 AND state = 'Running' AND lease_until_utc > UTC_TIMESTAMP(6)",
            ct: ct
        ) > 0;

    /// <summary>Estimated rows and bytes per group, from <c>information_schema</c> (cheap, not exact).</summary>
    public async Task<IReadOnlyDictionary<DataGroup, (long Rows, long Bytes)>> SizesAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<SizeRow>(
            """
            SELECT TABLE_NAME AS Name, CAST(COALESCE(TABLE_ROWS, 0) AS SIGNED) AS `Rows`,
                   CAST(COALESCE(DATA_LENGTH, 0) + COALESCE(INDEX_LENGTH, 0) AS SIGNED) AS Bytes
            FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_TYPE = 'BASE TABLE'
            """,
            readOnly: true,
            ct: ct
        );
        var byName = rows.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<DataGroup, (long, long)>();
        foreach (var (group, tables) in DataGroups.Tables)
        {
            long count = 0,
                bytes = 0;
            foreach (var table in tables)
            {
                if (byName.TryGetValue(table, out var size))
                {
                    count += size.Rows;
                    bytes += size.Bytes;
                }
            }

            result[group] = (count, bytes);
        }

        return result;
    }

    private sealed class SizeRow
    {
        public string Name { get; set; } = "";
        public long Rows { get; set; }
        public long Bytes { get; set; }
    }

    /// <summary>Starts clearing <paramref name="groups"/>. False when nothing was chosen, a wipe or a search rebuild is running, or the site is stopping.</summary>
    public async Task<bool> TryStartAsync(IReadOnlyCollection<DataGroup> groups, string actor, CancellationToken ct = default)
    {
        var chosen = groups.Distinct().OrderBy(g => g).ToList();
        if (chosen.Count == 0)
            return false;
        CancellationToken stopping;
        lock (_gate)
        {
            if (_disposed || _stopping.IsCancellationRequested)
                return false;
            stopping = _stopping.Token;
        }

        var token = Guid.NewGuid().ToString("N");
        var tables = chosen.SelectMany(g => DataGroups.Tables[g]).ToList();
        var acquired = await db.ExecuteAsync(
            """
            UPDATE data_reset_state SET state = 'Running', group_names = @names, tables_done = 0, tables_total = @total,
                current_table = NULL, started_utc = @started, finished_utc = NULL, error = NULL,
                lease_token = @token, lease_until_utc = UTC_TIMESTAMP(6) + INTERVAL 2 MINUTE
            WHERE id = 1 AND (state <> 'Running' OR lease_until_utc <= UTC_TIMESTAMP(6))
            """,
            new
            {
                token,
                names = string.Join(',', chosen),
                total = tables.Count,
                started = time.GetUtcNow().UtcDateTime,
            },
            ct
        );
        if (acquired == 0)
            return false;

        // Both sides take their own lease first and then look at the other, so at least one of two racing starts sees the other.
        if ((await rebuild.StatusAsync(ct)).State == SearchRebuildState.Running)
        {
            await db.ExecuteAsync(
                "UPDATE data_reset_state SET state = 'Idle', lease_token = NULL, lease_until_utc = NULL WHERE id = 1 AND lease_token = @token",
                new { token },
                CancellationToken.None
            );
            return false;
        }

        lock (_gate)
            _running = DbLane.RunInBackgroundAsync(() => RunAsync(token, chosen, tables, actor, stopping));
        return true;
    }

    private async Task RunAsync(string token, List<DataGroup> groups, List<string> tables, string actor, CancellationToken ct)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = KeepLeaseAsync(token, work);
        string? error = null;
        try
        {
            await using var conn = await db.OpenAsync(false, work.Token);
            await conn.ExecuteAsync(new CommandDefinition("SET FOREIGN_KEY_CHECKS = 0", cancellationToken: work.Token));
            // A table another session holds (a long read, a lock) fails the wipe with that table's name instead of hanging it.
            await conn.ExecuteAsync(new CommandDefinition("SET SESSION lock_wait_timeout = 10", cancellationToken: work.Token));
            try
            {
                var done = 0;
                foreach (var table in tables)
                {
                    work.Token.ThrowIfCancellationRequested();
                    await db.ExecuteAsync(
                        "UPDATE data_reset_state SET current_table = @table WHERE id = 1 AND lease_token = @token",
                        new { token, table },
                        work.Token
                    );
                    if (BeforeTable is { } hook)
                        await hook(table, work.Token);
                    // Table names come from the fixed map above, never from a request.
                    try
                    {
                        // TRUNCATE recreates the full-text index with this session's stopword setting. Migration 0015 builds the
                        // ngram indexes with stopwords OFF; with the default (ON) pieces like "al" and "li" are not indexed and
                        // names such as "Big Ali" stop matching.
                        var fullText = table is "search_players" or "search_alliances";
                        if (fullText)
                            await conn.ExecuteAsync(new CommandDefinition("SET SESSION innodb_ft_enable_stopword = OFF", cancellationToken: work.Token));
                        try
                        {
                            await conn.ExecuteAsync(new CommandDefinition($"TRUNCATE TABLE `{table}`", cancellationToken: work.Token));
                        }
                        finally
                        {
                            // Back to the global value. A failure here is logged, not thrown, so it cannot hide the TRUNCATE's own error.
                            if (fullText)
                            {
                                try
                                {
                                    await conn.ExecuteAsync("SET SESSION innodb_ft_enable_stopword = DEFAULT");
                                }
                                catch (Exception ex)
                                {
                                    logger?.LogWarning(ex, "Restoring the full-text stopword setting after clearing {Table} failed", table);
                                }
                            }
                        }
                    }
                    catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.LockWaitTimeout)
                    {
                        throw new InvalidOperationException(
                            $"Clearing table {table} timed out waiting for a lock held by another session; the tables after it were not cleared.",
                            ex
                        );
                    }
                    history?.InvalidateCounts(); // the snapshot tables are among the ones emptied; their cached counts are stale
                    if (DataGroups.Seeds.TryGetValue(table, out var seed))
                        await conn.ExecuteAsync(new CommandDefinition(seed, cancellationToken: work.Token));
                    done++;
                    await db.ExecuteAsync(
                        "UPDATE data_reset_state SET tables_done = @done WHERE id = 1 AND lease_token = @token",
                        new { token, done },
                        work.Token
                    );
                }
            }
            finally
            {
                try
                {
                    await conn.ExecuteAsync("SET FOREIGN_KEY_CHECKS = 1");
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Restoring foreign key checks after the data wipe failed");
                }
            }
        }
        catch (Exception ex)
        {
            var stopped = ex is OperationCanceledException && ct.IsCancellationRequested;
            error = stopped ? "Stopped: the site shut down." : ex.Message;
            if (!stopped)
                logger?.LogWarning(ex, "Clearing data failed");
        }
        finally
        {
            await work.CancelAsync();
            await heartbeat;
        }

        try
        {
            await db.ExecuteAsync(
                """
                UPDATE data_reset_state SET state = @state, error = @error, current_table = NULL,
                    finished_utc = @finished, lease_token = NULL, lease_until_utc = NULL
                WHERE id = 1 AND lease_token = @token
                """,
                new
                {
                    token,
                    state = error is null ? "Done" : "Failed",
                    error,
                    finished = time.GetUtcNow().UtcDateTime,
                }
            );
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Saving data wipe status failed");
        }

        // After the wipe, so clearing Logs keeps this line.
        await audit.WriteAsync(
            null,
            "admin.data.reset",
            string.Join(',', groups),
            $"groups={string.Join(',', groups)}; by={actor}",
            error is null ? "done" : "failed"
        );
    }

    private async Task KeepLeaseAsync(string token, CancellationTokenSource work)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15), time);
        try
        {
            while (await timer.WaitForNextTickAsync(work.Token))
            {
                var renewed = await db.ExecuteAsync(
                    """
                    UPDATE data_reset_state SET lease_until_utc = UTC_TIMESTAMP(6) + INTERVAL 2 MINUTE
                    WHERE id = 1 AND lease_token = @token AND lease_until_utc > UTC_TIMESTAMP(6)
                    """,
                    new { token },
                    work.Token
                );
                if (renewed == 0)
                {
                    await work.CancelAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Renewing the data wipe lease failed");
            await work.CancelAsync();
        }
    }

    /// <summary>
    /// Puts back a seed row a wipe emptied when the site stopped between its TRUNCATE and its INSERT (without the
    /// <c>search_rebuild_state</c> row a rebuild could never start again).
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken) => DbLane.RunInBackgroundAsync(() => RestoreSeedRowsAsync(cancellationToken));

    private async Task RestoreSeedRowsAsync(CancellationToken cancellationToken)
    {
        foreach (var (table, seed) in DataGroups.Seeds)
        {
            try
            {
                await db.ExecuteAsync(seed.Replace("INSERT INTO", "INSERT IGNORE INTO", StringComparison.Ordinal), ct: cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Restoring the seed row of {Table} failed", table);
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task cancellation;
        lock (_gate)
        {
            if (_disposed)
                return;
            cancellation = _stopping.CancelAsync();
        }

        await cancellation;
        try
        {
            await Completion.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _stopping.Dispose();
        }
    }
}
