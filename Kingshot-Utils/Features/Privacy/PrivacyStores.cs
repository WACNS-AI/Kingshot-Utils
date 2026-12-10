using System.Globalization;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Privacy;

/// <summary>What one store holds about one user: how many rows, and when it last changed.</summary>
public sealed record StoreCount(long Rows, DateTime? LastChangeUtc);

/// <summary>
/// Implemented by a feature that owns per-user rows (or by <see cref="UserTableStores"/> for the plain ones). The Privacy page asks every
/// store for its count; <see cref="ClearForUserAsync"/> is only called for a store whose descriptor says <c>UserClearable</c>.
/// </summary>
public interface IPrivacyStore
{
    string Key { get; }

    Task<StoreCount> CountForUserAsync(long userId, CancellationToken ct);

    /// <summary>Deletes what the user may clear and returns how many rows went.</summary>
    Task<int> ClearForUserAsync(long userId, CancellationToken ct);
}

/// <summary>A table with one user column, counted and (when allowed) cleared by one statement each. Table and column names are code, never input.</summary>
internal sealed class UserTableStore(
    IMySqlDb db,
    string key,
    string userColumn,
    string? lastColumn,
    string? clearWhere = null,
    string? table = null
) : IPrivacyStore
{
    private readonly string _table = table ?? key;

    private sealed class Row
    {
        public long Rows { get; set; }
        public DateTime? Last { get; set; }
    }

    public string Key => key;

    public async Task<StoreCount> CountForUserAsync(long userId, CancellationToken ct)
    {
        var last = lastColumn is null ? "NULL" : $"MAX(`{lastColumn}`)";
        var rows = await db.QueryAsync<Row>($"SELECT COUNT(*) AS Rows, {last} AS Last FROM `{_table}` WHERE `{userColumn}` = @userId", new { userId }, ct: ct);
        var row = rows.FirstOrDefault();
        return new StoreCount(row?.Rows ?? 0, row?.Last is { } l ? DateTime.SpecifyKind(l, DateTimeKind.Utc) : null);
    }

    public Task<int> ClearForUserAsync(long userId, CancellationToken ct) =>
        clearWhere is null
            ? Task.FromResult(0)
            : db.ExecuteAsync($"DELETE FROM `{_table}` WHERE `{userColumn}` = @userId AND {clearWhere}", new { userId }, ct: ct);
}

/// <summary>
/// The per-user stores the Privacy page counts. Which of them the user may clear is the descriptor's <c>UserClearable</c>; the statement is here.
/// Refresh history is cleared except for the last hour, which the refresh limit still reads (clearing must not reset the allowance).
/// </summary>
public static class UserTableStores
{
    /// <summary>The keys that have a store here (the coverage test reads it).</summary>
    public static readonly IReadOnlyList<string> Keys = Build(null!).Select(s => s.Key).ToList();

    public static IReadOnlyList<IPrivacyStore> Build(IMySqlDb db) =>
        [
            new UserTableStore(db, "users", "id", "created_utc"),
            new UserTableStore(db, "user_logins", "user_id", "created_utc"),
            new UserTableStore(db, "user_roles", "user_id", null),
            new UserTableStore(db, "user_plans", "user_id", "starts_utc"),
            new UserTableStore(db, "user_preference", "user_id", "updated_utc"),
            new UserTableStore(db, "user_locale", "user_id", "updated_utc"),
            new UserTableStore(db, "user_passwords", "user_id", "updated_utc"),
            new UserTableStore(db, "password_links", "user_id", "created_utc"),
            new UserTableStore(db, "governor_links", "user_id", "linked_utc"),
            new UserTableStore(db, "governor_verifications", "user_id", "verified_utc"),
            new UserTableStore(db, "governor_claims", "claimant_user_id", "created_utc"),
            new UserTableStore(db, "verification_attempts", "user_id", "created_utc"),
            new UserTableStore(db, "verification_checks", "user_id", "checked_utc"),
            new UserTableStore(db, "advisor_accounts", "user_id", null),
            new UserTableStore(db, "watchlist", "added_by_user_id", "added_utc"),
            new UserTableStore(db, "event_signups", "user_id", "updated_utc"),
            new UserTableStore(db, "player_removal_requests", "user_id", "created_utc"),
            new UserTableStore(db, "gift_receipt_seen", "user_id", "seen_utc"),
            new UserTableStore(db, "claim_runs", "user_id", "started_utc"),
            new UserTableStore(db, "notification_delivery", "user_id", "created_utc"),
            new UserTableStore(db, "notification_pref", "user_id", null),
            new UserTableStore(db, "notification_user_settings", "user_id", "updated_utc"),
            new UserTableStore(db, "user_recent_search", "user_id", "used_utc", clearWhere: "1 = 1"),
            new UserTableStore(db, "user_nav_seen", "user_id", "seen_utc", clearWhere: "1 = 1"),
            new UserTableStore(db, "refresh_log", "user_id", "requested_utc", clearWhere: "requested_utc < UTC_TIMESTAMP(6) - INTERVAL 1 HOUR"),
        ];

    /// <summary>The same text as a number for a page (invariant, no separators).</summary>
    public static string N(long n) => n.ToString(CultureInfo.InvariantCulture);
}
