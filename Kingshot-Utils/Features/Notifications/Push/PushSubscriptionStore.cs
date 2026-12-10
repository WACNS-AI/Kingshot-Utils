using System.Security.Cryptography;
using System.Text;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Secrets;

namespace Kingshot_Utils.Features.Notifications.Push;

/// <summary>
/// All SQL of <c>push_subscription</c>. The endpoint and the browser's keys are stored encrypted (<see cref="SecretPurposes.PushEndpoint"/>);
/// <c>endpoint_hash</c> is the lookup. Only devices made for the current VAPID key count and receive messages.
/// </summary>
public sealed class PushSubscriptionStore(IMySqlDb db, ISecretProtector protector, PushKeyService keys, TimeProvider time)
{
    private sealed class Row
    {
        public long Id { get; set; }
        public string EndpointProtected { get; set; } = "";
        public string P256dhProtected { get; set; } = "";
        public string AuthProtected { get; set; } = "";
    }

    private sealed class DeviceRow
    {
        public long Id { get; set; }
        public string? Label { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? LastOkUtc { get; set; }
        public string KeyFingerprint { get; set; } = "";
    }

    public static string HashEndpoint(string endpoint) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));

    private string CurrentFingerprint() => keys.Current()?.Fingerprint ?? "";

    /// <summary>
    /// Adds a device, or refreshes the one with the same endpoint (the browser is the same; it may now belong to another account on a
    /// shared phone). Past <paramref name="maxPerUser"/> the user's oldest devices are removed.
    /// </summary>
    public async Task UpsertAsync(long userId, string endpoint, string p256dh, string auth, string? label, int maxPerUser, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await db.ExecuteAsync(
                """
                INSERT INTO push_subscription (user_id, endpoint_hash, endpoint_protected, p256dh_protected, auth_protected, key_fingerprint, label, created_utc)
                VALUES (@userId, @hash, @endpoint, @p256dh, @auth, @fingerprint, @label, @now)
                ON DUPLICATE KEY UPDATE user_id = VALUES(user_id), endpoint_protected = VALUES(endpoint_protected), p256dh_protected = VALUES(p256dh_protected),
                    auth_protected = VALUES(auth_protected), key_fingerprint = VALUES(key_fingerprint), label = VALUES(label), created_utc = VALUES(created_utc), fail_count = 0
                """,
                new
                {
                    userId,
                    hash = HashEndpoint(endpoint),
                    endpoint = protector.Protect(SecretPurposes.PushEndpoint, endpoint),
                    p256dh = protector.Protect(SecretPurposes.PushEndpoint, p256dh),
                    auth = protector.Protect(SecretPurposes.PushEndpoint, auth),
                    fingerprint = CurrentFingerprint(),
                    label,
                    now,
                },
                ct
            )
            .ConfigureAwait(false);
        await db.ExecuteAsync(
                "DELETE FROM push_subscription WHERE user_id = @userId AND id NOT IN (SELECT id FROM (SELECT id FROM push_subscription WHERE user_id = @userId ORDER BY created_utc DESC, id DESC LIMIT @max) keep)",
                new { userId, max = Math.Max(1, maxPerUser) },
                ct
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The browser renewed its subscription: the row found by the <b>old</b> endpoint takes the new endpoint and keys. The key fingerprint
    /// is kept: the worker renews with the old subscription's options, so a device made for an older VAPID key stays stale (and Home
    /// still asks) until the page subscribes it again with the current key. False when the old
    /// endpoint is unknown (or the new one already belongs to another row).
    /// </summary>
    public async Task<bool> RenewAsync(string oldEndpoint, string endpoint, string p256dh, string auth, CancellationToken ct)
    {
        try
        {
            var changed = await db.ExecuteAsync(
                    """
                    UPDATE push_subscription SET endpoint_hash = @newHash, endpoint_protected = @endpoint, p256dh_protected = @p256dh, auth_protected = @auth,
                        fail_count = 0
                    WHERE endpoint_hash = @oldHash
                    """,
                    new
                    {
                        oldHash = HashEndpoint(oldEndpoint),
                        newHash = HashEndpoint(endpoint),
                        endpoint = protector.Protect(SecretPurposes.PushEndpoint, endpoint),
                        p256dh = protector.Protect(SecretPurposes.PushEndpoint, p256dh),
                        auth = protector.Protect(SecretPurposes.PushEndpoint, auth),
                    },
                    ct
                )
                .ConfigureAwait(false);
            return changed > 0;
        }
        catch (MySqlConnector.MySqlException ex) when (ex.ErrorCode == MySqlConnector.MySqlErrorCode.DuplicateKeyEntry)
        {
            return false;
        }
    }

    /// <summary>
    /// The number of the user's devices made for the current VAPID key (spec 6.8, for S9 Home's push prompt). Devices left over from an
    /// older key do not count, so Home asks again. One indexed count on <c>ix_push_user</c>.
    /// </summary>
    public async Task<int> CountForUserAsync(long userId, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM push_subscription WHERE user_id = @userId AND key_fingerprint = @fingerprint", new { userId, fingerprint = CurrentFingerprint() }, ct)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<PushDevice>> DevicesAsync(long userId, CancellationToken ct)
    {
        var fingerprint = CurrentFingerprint();
        var rows = await db.QueryAsync<DeviceRow>(
                "SELECT id AS Id, label AS Label, created_utc AS CreatedUtc, last_ok_utc AS LastOkUtc, key_fingerprint AS KeyFingerprint FROM push_subscription WHERE user_id = @userId ORDER BY created_utc DESC, id DESC",
                new { userId },
                readOnly: true,
                ct: ct
            )
            .ConfigureAwait(false);
        return rows.Select(r => new PushDevice(r.Id, r.Label, r.CreatedUtc, r.LastOkUtc, r.KeyFingerprint != fingerprint)).ToList();
    }

    /// <summary>The user's current devices, decrypted, for a send. A row that cannot be decrypted (a changed master key) is skipped.</summary>
    public async Task<IReadOnlyList<PushTarget>> TargetsAsync(long userId, CancellationToken ct)
    {
        var rows = await db.QueryAsync<Row>(
                "SELECT id AS Id, endpoint_protected AS EndpointProtected, p256dh_protected AS P256dhProtected, auth_protected AS AuthProtected FROM push_subscription WHERE user_id = @userId AND key_fingerprint = @fingerprint ORDER BY id",
                new { userId, fingerprint = CurrentFingerprint() },
                ct: ct
            )
            .ConfigureAwait(false);
        var result = new List<PushTarget>();
        foreach (var r in rows)
        {
            var endpoint = protector.Unprotect(SecretPurposes.PushEndpoint, r.EndpointProtected);
            var p256dh = protector.Unprotect(SecretPurposes.PushEndpoint, r.P256dhProtected);
            var auth = protector.Unprotect(SecretPurposes.PushEndpoint, r.AuthProtected);
            if (endpoint is not null && p256dh is not null && auth is not null)
                result.Add(new PushTarget(r.Id, endpoint, p256dh, auth));
        }

        return result;
    }

    /// <summary>Of <paramref name="userIds"/>, the ones with at least one current device.</summary>
    public async Task<IReadOnlySet<long>> UsersWithDeviceAsync(IReadOnlyCollection<long> userIds, CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new HashSet<long>();
        var found = await db.QueryAsync<long>(
                "SELECT DISTINCT user_id FROM push_subscription WHERE key_fingerprint = @fingerprint AND user_id IN @ids",
                new { fingerprint = CurrentFingerprint(), ids = userIds },
                readOnly: true,
                ct: ct
            )
            .ConfigureAwait(false);
        return found.ToHashSet();
    }

    public async Task<int> StaleCountAsync(CancellationToken ct) =>
        await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM push_subscription WHERE key_fingerprint <> @fingerprint", new { fingerprint = CurrentFingerprint() }, ct).ConfigureAwait(false);

    public async Task<int> TotalCountAsync(CancellationToken ct) =>
        await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM push_subscription", null, ct).ConfigureAwait(false);

    /// <summary>Removes one of the user's devices. False when it is not theirs.</summary>
    public async Task<bool> RemoveAsync(long userId, long id, CancellationToken ct) =>
        await db.ExecuteAsync("DELETE FROM push_subscription WHERE id = @id AND user_id = @userId", new { id, userId }, ct).ConfigureAwait(false) > 0;

    /// <summary>Removes the user's device with this endpoint (the browser turned alerts off).</summary>
    public async Task<bool> RemoveByEndpointAsync(long userId, string endpoint, CancellationToken ct) =>
        await db.ExecuteAsync("DELETE FROM push_subscription WHERE endpoint_hash = @hash AND user_id = @userId", new { hash = HashEndpoint(endpoint), userId }, ct).ConfigureAwait(false) > 0;

    /// <summary>The push service said the endpoint is gone (404 or 410): the browser removed it.</summary>
    public Task DeleteAsync(long id, CancellationToken ct) => db.ExecuteAsync("DELETE FROM push_subscription WHERE id = @id", new { id }, ct);

    /// <summary>Removes every device of the user (their privacy removal).</summary>
    public async Task<int> RemoveAllForUserAsync(long userId, CancellationToken ct) =>
        await db.ExecuteAsync("DELETE FROM push_subscription WHERE user_id = @userId", new { userId }, ct).ConfigureAwait(false);

    public Task MarkOkAsync(long id, CancellationToken ct) =>
        db.ExecuteAsync("UPDATE push_subscription SET last_ok_utc = @now, fail_count = 0 WHERE id = @id", new { id, now = time.GetUtcNow().UtcDateTime }, ct);

    /// <summary>Counts a failure. A device is never removed for failures other than 404 and 410.</summary>
    public Task MarkFailedAsync(long id, CancellationToken ct) => db.ExecuteAsync("UPDATE push_subscription SET fail_count = fail_count + 1 WHERE id = @id", new { id }, ct);
}
