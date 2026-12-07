using Kingshot_Utils.Data;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Admin;

/// <summary>The two manager switches: the role counts at all, and managers may change things on staff pages.</summary>
public sealed record ManagerSwitches(bool RoleEnabled, bool CanChange);

/// <summary>
/// What the staff policy asks at request time: the manager switches (their own table, written only by the owner endpoint, so no other
/// settings save can undo them) and whether an account still holds the manager role in the database (the cookie claim alone is not
/// trusted). Both answers are cached for a few seconds, so a change takes effect within <see cref="CacheSeconds"/> at the latest, and
/// at once when it is made through <see cref="SetSwitchesAsync"/> or <see cref="Forget"/>.
/// </summary>
public sealed class ManagerAccess(IMySqlDb db, IMemoryCache cache, TimeProvider time)
{
    public const int CacheSeconds = 5;
    private const string SwitchesKey = "manager-switches";

    private sealed class SwitchRow
    {
        public bool RoleEnabled { get; set; }
        public bool CanChange { get; set; }
    }

    private static string RoleKey(long userId) => $"manager-role:{userId}";

    /// <summary>The switches. A missing row (not migrated) reads as the defaults: role on, changes off.</summary>
    public async Task<ManagerSwitches> GetSwitchesAsync(CancellationToken ct = default)
    {
        if (cache.TryGetValue(SwitchesKey, out ManagerSwitches? cached) && cached is not null)
            return cached;

        var row = await db.QuerySingleOrDefaultAsync<SwitchRow>(
            "SELECT role_enabled AS RoleEnabled, can_change AS CanChange FROM manager_switches WHERE id = 1",
            ct: ct
        );
        var switches = row is null ? new ManagerSwitches(true, false) : new ManagerSwitches(row.RoleEnabled, row.CanChange);
        cache.Set(SwitchesKey, switches, TimeSpan.FromSeconds(CacheSeconds));
        return switches;
    }

    /// <summary>Saves both switches (owner endpoint only) and drops the cached answer.</summary>
    public async Task SetSwitchesAsync(bool roleEnabled, bool canChange, CancellationToken ct = default)
    {
        await db.ExecuteAsync(
            "INSERT INTO manager_switches (id, role_enabled, can_change, updated_utc) VALUES (1, @roleEnabled, @canChange, @now) "
                + "ON DUPLICATE KEY UPDATE role_enabled = @roleEnabled, can_change = @canChange, updated_utc = @now",
            new { roleEnabled, canChange, now = time.GetUtcNow().UtcDateTime },
            ct
        );
        cache.Remove(SwitchesKey);
    }

    /// <summary>Whether the account holds the manager role right now (and is not banned), read from the database, cached briefly.</summary>
    public async Task<bool> HoldsRoleAsync(long userId, CancellationToken ct = default)
    {
        if (cache.TryGetValue(RoleKey(userId), out bool cached))
            return cached;

        var held =
            await db.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM user_roles ur JOIN roles r ON r.id = ur.role_id JOIN users u ON u.id = ur.user_id "
                    + "WHERE ur.user_id = @userId AND r.role_key = 'manager' AND u.banned_utc IS NULL",
                new { userId },
                ct
            ) > 0;
        cache.Set(RoleKey(userId), held, TimeSpan.FromSeconds(CacheSeconds));
        return held;
    }

    /// <summary>Drops the cached role answer for the account, so a grant or removal applies on its next request.</summary>
    public void Forget(long userId) => cache.Remove(RoleKey(userId));
}
