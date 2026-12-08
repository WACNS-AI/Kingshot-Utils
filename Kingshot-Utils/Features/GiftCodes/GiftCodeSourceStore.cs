using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.GiftCodes;

public enum SourceState
{
    /// <summary>Added, not checked yet.</summary>
    New,
    Ok,

    /// <summary>The last check failed for a reason that may pass (timeout, 5xx, no codes found).</summary>
    Failed,

    /// <summary>The site refuses automated fetching (403, a challenge page, robots.txt). Skipped until retried.</summary>
    Unavailable,
}

public sealed record GiftCodeSource(
    long Id,
    string Name,
    string Url,
    string Kind,
    string? StartMarker,
    string? EndMarker,
    bool Enabled,
    bool Trusted,
    SourceState State,
    DateTime? LastCheckedUtc,
    DateTime? LastOkUtc,
    string? LastError,
    int? LastFound,
    bool RobotsPermission = false,
    string? RobotsPermissionNote = null
);

/// <summary>The public pages the site reads gift codes from. The owner adds, removes, enables, disables and trusts them.</summary>
public sealed class GiftCodeSourceStore(IMySqlDb db, TimeProvider time)
{
    public const int MaxName = 80;
    public const int MaxUrl = 500;
    public const int MaxMarker = 120;
    public const int MaxError = 300;
    public const int MaxRobotsNote = 300;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private sealed class Row
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string Url { get; set; } = "";
        public string Kind { get; set; } = "";
        public string? StartMarker { get; set; }
        public string? EndMarker { get; set; }
        public bool Enabled { get; set; }
        public bool Trusted { get; set; }
        public string State { get; set; } = "";
        public DateTime? LastCheckedUtc { get; set; }
        public DateTime? LastOkUtc { get; set; }
        public string? LastError { get; set; }
        public int? LastFound { get; set; }
        public bool RobotsPermission { get; set; }
        public string? RobotsPermissionNote { get; set; }
    }

    private static DateTime? Utc(DateTime? d) => d is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    public async Task<IReadOnlyList<GiftCodeSource>> AllAsync(CancellationToken ct = default) =>
        (
            await db.QueryAsync<Row>(
                "SELECT id AS Id, name AS Name, url AS Url, kind AS Kind, start_marker AS StartMarker, end_marker AS EndMarker, "
                    + "enabled AS Enabled, trusted AS Trusted, state AS State, last_checked_utc AS LastCheckedUtc, "
                    + "last_ok_utc AS LastOkUtc, last_error AS LastError, last_found AS LastFound, robots_permission AS RobotsPermission, "
                    + "robots_permission_note AS RobotsPermissionNote FROM gift_code_sources ORDER BY id",
                ct: ct
            )
        )
            .Select(r => new GiftCodeSource(
                r.Id,
                r.Name,
                r.Url,
                r.Kind,
                r.StartMarker,
                r.EndMarker,
                r.Enabled,
                r.Trusted,
                Enum.Parse<SourceState>(r.State, ignoreCase: true),
                Utc(r.LastCheckedUtc),
                Utc(r.LastOkUtc),
                r.LastError,
                r.LastFound,
                r.RobotsPermission,
                r.RobotsPermissionNote
            ))
            .ToList();

    /// <summary>Adds an enabled source. Callers validate the fields.</summary>
    public Task<long> AddAsync(
        string name,
        string url,
        string kind,
        string? startMarker,
        string? endMarker,
        bool trusted,
        CancellationToken ct = default
    ) => AddAsync(name, url, kind, startMarker, endMarker, trusted, false, null, ct);

    /// <summary>
    /// Adds an enabled source, with the owner's robots exception (<paramref name="robotsPermission"/>: the fetcher skips
    /// robots.txt for this source) and the note saying who granted it. Callers validate the fields.
    /// </summary>
    public Task<long> AddAsync(
        string name,
        string url,
        string kind,
        string? startMarker,
        string? endMarker,
        bool trusted,
        bool robotsPermission,
        string? robotsPermissionNote,
        CancellationToken ct = default
    ) =>
        db.ExecuteScalarAsync<long>(
            """
            INSERT INTO gift_code_sources (name, url, kind, start_marker, end_marker, enabled, trusted, robots_permission,
                robots_permission_note, created_utc)
            VALUES (@name, @url, @kind, @startMarker, @endMarker, TRUE, @trusted, @robotsPermission, @robotsPermissionNote, @now);
            SELECT LAST_INSERT_ID();
            """,
            new
            {
                name,
                url,
                kind,
                startMarker,
                endMarker,
                trusted,
                robotsPermission,
                robotsPermissionNote,
                now = Now,
            },
            ct
        );

    /// <summary>Sets the owner's robots exception for one source and the note saying who granted it and when.</summary>
    public async Task<bool> SetRobotsPermissionAsync(long id, bool permitted, string? note, CancellationToken ct = default) =>
        await db.ExecuteAsync(
            "UPDATE gift_code_sources SET robots_permission = @permitted, robots_permission_note = @note WHERE id = @id",
            new
            {
                id,
                permitted,
                note,
            },
            ct
        ) > 0;

    public async Task<bool> SetEnabledAsync(long id, bool enabled, CancellationToken ct = default) =>
        await db.ExecuteAsync("UPDATE gift_code_sources SET enabled = @enabled WHERE id = @id", new { id, enabled }, ct) > 0;

    public async Task<bool> SetTrustedAsync(long id, bool trusted, CancellationToken ct = default) =>
        await db.ExecuteAsync("UPDATE gift_code_sources SET trusted = @trusted WHERE id = @id", new { id, trusted }, ct) > 0;

    /// <summary>Removes the source. Codes it found stay (their "found by" keeps its name).</summary>
    public async Task<bool> RemoveAsync(long id, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM gift_code_sources WHERE id = @id", new { id }, ct) > 0;

    /// <summary>Clears an unavailable or failed state so the next check tries the source again.</summary>
    public async Task<bool> ResetAsync(long id, CancellationToken ct = default) =>
        await db.ExecuteAsync("UPDATE gift_code_sources SET state = 'new', last_error = NULL WHERE id = @id", new { id }, ct) > 0;

    /// <summary>Stores the outcome of one check of the source.</summary>
    public Task RecordAsync(long id, SourceState state, int? found, string? error, CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE gift_code_sources SET state = @state, last_checked_utc = @now, last_found = @found, last_error = @error, "
                + "last_ok_utc = IF(@state = 'ok', @now, last_ok_utc) WHERE id = @id",
            new
            {
                id,
                state = state.ToString().ToLowerInvariant(),
                now = Now,
                found,
                error = error is null ? null
                : error.Length <= MaxError ? error
                : error[..MaxError],
            },
            ct
        );
}
