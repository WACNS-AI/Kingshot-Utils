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

    internal sealed class Row
    {
        public string StoreKey { get; set; } = "";
        public long RowTotal { get; set; }
        public DateTime? LastUtc { get; set; }
    }

    public string Key => key;

    /// <summary>
    /// The one-row count of this store for <c>@userId</c>, shaped so many stores can be joined with <c>UNION ALL</c> into one round trip.
    /// The aliases avoid MySQL 8 reserved words (<c>ROWS</c> is one).
    /// </summary>
    internal string CountSql()
    {
        var last = lastColumn is null ? "CAST(NULL AS DATETIME(6))" : $"MAX(`{lastColumn}`)";
        return $"SELECT '{key}' AS StoreKey, COUNT(*) AS RowTotal, {last} AS LastUtc FROM `{_table}` WHERE `{userColumn}` = @userId";
    }

    internal static StoreCount ToCount(Row? row) =>
        new(row?.RowTotal ?? 0, row?.LastUtc is { } l ? DateTime.SpecifyKind(l, DateTimeKind.Utc) : null);

    public async Task<StoreCount> CountForUserAsync(long userId, CancellationToken ct) =>
        ToCount((await db.QueryAsync<Row>(CountSql(), new { userId }, ct: ct)).FirstOrDefault());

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
            new UserTableStore(db, "user_home_visit", "user_id", "last_utc", clearWhere: "1 = 1"),
            new UserTableStore(db, "user_targets", "user_id", "updated_utc"),
            new UserTableStore(db, "user_target_groups", "user_id", null),
            new UserTableStore(db, "target_alerts", "user_id", "created_utc"),
            new UserTableStore(db, "user_feedback", "user_id", "created_utc"),
            new UserTableStore(db, "refresh_log", "user_id", "requested_utc", clearWhere: "requested_utc < UTC_TIMESTAMP(6) - INTERVAL 1 HOUR"),
        ];

    /// <summary>
    /// Counts every plain table store in <paramref name="stores"/> for one user with a single statement (one <c>UNION ALL</c>), so the page does
    /// not make a round trip per store. Stores that are not plain tables are left out; the caller asks them one by one.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, StoreCount>> CountAllAsync(IMySqlDb db, IEnumerable<IPrivacyStore> stores, long userId, CancellationToken ct)
    {
        var plain = stores.OfType<UserTableStore>().ToList();
        if (plain.Count == 0)
            return new Dictionary<string, StoreCount>(StringComparer.Ordinal);
        var sql = string.Join("\nUNION ALL\n", plain.Select(s => s.CountSql()));
        var rows = await db.QueryAsync<UserTableStore.Row>(sql, new { userId }, ct: ct);
        var byKey = rows.ToDictionary(r => r.StoreKey, StringComparer.Ordinal);
        return plain.ToDictionary(s => s.Key, s => UserTableStore.ToCount(byKey.GetValueOrDefault(s.Key)), StringComparer.Ordinal);
    }

    /// <summary>The same text as a number for a page (invariant, no separators).</summary>
    public static string N(long n) => n.ToString(CultureInfo.InvariantCulture);
}
