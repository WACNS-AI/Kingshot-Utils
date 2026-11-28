using System.Data;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Secrets;

namespace Kingshot_Utils.MightPulse.Keys;

public sealed record ApiKeyRecord(
    int Id,
    string Label,
    string Last4,
    bool Enabled,
    bool Invalid,
    DateTime CreatedUtc,
    DateTime? LastUsedUtc,
    bool Undecryptable = false,
    bool? Mighty = null,
    DateTime? TierCheckedUtc = null,
    string AccountGroup = "default",
    int? AccountId = null,
    string? AccountName = null
);

public sealed class DuplicateApiKeyException : Exception
{
    public DuplicateApiKeyException() : base("This API key is already saved.") { }
}

/// <summary>The part of the key store the key pool depends on (a seam so the pool can be tested without a database).</summary>
public interface IApiKeyStore
{
    event Action? Changed;
    Task<IReadOnlyList<(ApiKeyRecord Record, string Secret)>> ListUsableAsync(CancellationToken ct = default);
    Task MarkInvalidAsync(int id, CancellationToken ct = default);
    Task TouchAsync(int id, DateTime utc, CancellationToken ct = default);

    /// <summary>Records whether the key is on the Mighty plan (null: unknown).</summary>
    Task SetTierAsync(int id, bool? mighty, CancellationToken ct = default);
}

/// <summary>MightPulse API keys, stored encrypted. Secrets leave this class only through <see cref="ListUsableAsync"/>.</summary>
public sealed class ApiKeyStore(IMySqlDb db, ISecretProtector protector, ILogger<ApiKeyStore> logger) : IApiKeyStore
{
    private const string AddLockExpr = "LEFT(CONCAT('api-key-add:', DATABASE()), 64)";
    private const string Columns =
        "k.id AS Id, k.label AS Label, k.last4 AS Last4, k.enabled AS Enabled, k.invalid AS Invalid, "
        + "k.created_utc AS CreatedUtc, k.last_used_utc AS LastUsedUtc, k.mighty AS Mighty, "
        + "k.tier_checked_utc AS TierCheckedUtc, k.account_group AS AccountGroup, "
        + "a.id AS AccountId, a.name AS AccountName";

    private class Row
    {
        public int Id { get; set; }
        public string Label { get; set; } = "";
        public string Last4 { get; set; } = "";
        public bool Enabled { get; set; }
        public bool Invalid { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime? LastUsedUtc { get; set; }
        public bool? Mighty { get; set; }
        public DateTime? TierCheckedUtc { get; set; }
        public string AccountGroup { get; set; } = "default";
        public int? AccountId { get; set; }
        public string? AccountName { get; set; }

        public ApiKeyRecord ToRecord() => new(Id, Label, Last4, Enabled, Invalid, CreatedUtc, LastUsedUtc, false, Mighty, TierCheckedUtc, AccountGroup, AccountId, AccountName);
    }

    private sealed class SecretRow : Row
    {
        public string EncryptedKey { get; set; } = "";
    }

    /// <summary>Raised after any change to the stored keys.</summary>
    public event Action? Changed;

    public async Task<IReadOnlyList<ApiKeyRecord>> ListAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<SecretRow>($"SELECT {Columns}, k.encrypted_key AS EncryptedKey FROM api_keys k "
            + "LEFT JOIN api_key_accounts a ON a.group_key = k.account_group ORDER BY k.id", ct: ct);
        // Undecryptable is computed, never stored: it usually means the wrong Secrets:MasterKey, and the right one makes it go away.
        return rows.Select(r =>
                r.ToRecord() with
                {
                    Undecryptable = protector.Unprotect(SecretPurposes.MightPulseKey, r.EncryptedKey) is null,
                }
            )
            .ToList();
    }

    public async Task<IReadOnlyList<(ApiKeyRecord Record, string Secret)>> ListUsableAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<SecretRow>(
            $"SELECT {Columns}, k.encrypted_key AS EncryptedKey FROM api_keys k "
                + "LEFT JOIN api_key_accounts a ON a.group_key = k.account_group "
                + "WHERE k.enabled = 1 AND k.invalid = 0 ORDER BY k.id",
            ct: ct
        );
        var usable = new List<(ApiKeyRecord, string)>();
        foreach (var row in rows)
        {
            var secret = protector.Unprotect(SecretPurposes.MightPulseKey, row.EncryptedKey);
            if (secret is null)
            {
                // Not a verdict on the key: a wrong master key looks exactly like this. Leave the row alone so the right key works again.
                logger.LogError(
                    "MightPulse API key {KeyId} cannot be decrypted and is skipped. Check that Secrets:MasterKey is the key the secrets were saved under.",
                    row.Id
                );
                continue;
            }

            usable.Add((row.ToRecord(), secret));
        }

        return usable;
    }

    /// <summary>One key's secret, whatever its state, or null when it is missing or cannot be decrypted.</summary>
    public async Task<string?> SecretOfAsync(int id, CancellationToken ct = default)
    {
        var enc = await db.QuerySingleOrDefaultAsync<string>("SELECT encrypted_key FROM api_keys WHERE id = @id", new { id }, ct: ct);
        return enc is null ? null : protector.Unprotect(SecretPurposes.MightPulseKey, enc);
    }

    public async Task SetTierAsync(int id, bool? mighty, CancellationToken ct = default)
    {
        await db.ExecuteAsync(
            "UPDATE api_keys SET mighty = @mighty, tier_checked_utc = UTC_TIMESTAMP(6) WHERE id = @id",
            new { id, mighty },
            ct
        );
        Changed?.Invoke();
    }

    public async Task<int> AddAsync(string label, string secret, CancellationToken ct = default, string accountGroup = "default")
    {
        label = label.Trim();
        accountGroup = accountGroup.Trim();
        var last4 = secret.Length >= 4 ? secret[^4..] : secret.PadLeft(4, '*');
        // Protected values are randomized, so comparing ciphertext or last4 cannot identify duplicates.
        // This database-scoped lock also serializes additions made by different site instances.
        await using var conn = await db.OpenAsync(false, ct);
        var locked = await conn.ExecuteScalarAsync<int?>(
            new CommandDefinition($"SELECT GET_LOCK({AddLockExpr}, 10)", cancellationToken: ct)
        );
        if (locked != 1)
            throw new InvalidOperationException("Could not acquire the API key addition lock.");

        int id;
        try
        {
            var stored = await conn.QueryAsync<string>(new CommandDefinition("SELECT encrypted_key FROM api_keys", cancellationToken: ct));
            if (stored.Any(enc => string.Equals(protector.Unprotect(SecretPurposes.MightPulseKey, enc), secret, StringComparison.Ordinal)))
                throw new DuplicateApiKeyException();

            await using var transaction = await conn.BeginTransactionAsync(ct);
            id = await conn.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    """
                    INSERT INTO api_keys (label, encrypted_key, last4, enabled, invalid, created_utc, account_group)
                    VALUES (@label, @enc, @last4, 1, 0, UTC_TIMESTAMP(6), @accountGroup);
                    UPDATE api_keys SET label = CONCAT('Key ', id)
                    WHERE id = LAST_INSERT_ID() AND @label = '';
                    SELECT LAST_INSERT_ID();
                    """,
                    new
                    {
                        label,
                        enc = protector.Protect(SecretPurposes.MightPulseKey, secret),
                        last4,
                        accountGroup,
                    },
                    transaction,
                    cancellationToken: ct
                )
            );
            await transaction.CommitAsync(ct);
        }
        finally
        {
            if (conn.State == ConnectionState.Open)
                await conn.ExecuteScalarAsync<int?>(new CommandDefinition($"SELECT RELEASE_LOCK({AddLockExpr})"));
        }
        Changed?.Invoke();
        return id;
    }

    public async Task SetEnabledAsync(int id, bool enabled, CancellationToken ct = default)
    {
        // Turning a key back on also clears "rejected": the owner is vouching for it, and a still-bad key is flagged again on its next 401.
        await db.ExecuteAsync(
            "UPDATE api_keys SET enabled = @enabled, invalid = CASE WHEN @enabled THEN 0 ELSE invalid END WHERE id = @id",
            new { id, enabled },
            ct
        );
        Changed?.Invoke();
    }

    public async Task SetAccountGroupAsync(int id, string accountGroup, CancellationToken ct = default)
    {
        await db.ExecuteAsync("UPDATE api_keys SET account_group = @accountGroup WHERE id = @id", new { id, accountGroup = accountGroup.Trim() }, ct);
        Changed?.Invoke();
    }

    /// <summary>Flags the key as rejected by the API and disables it.</summary>
    public async Task MarkInvalidAsync(int id, CancellationToken ct = default)
    {
        await db.ExecuteAsync("UPDATE api_keys SET invalid = 1, enabled = 0 WHERE id = @id", new { id }, ct);
        Changed?.Invoke();
    }

    public async Task DeleteAsync(int id, CancellationToken ct = default)
    {
        await db.ExecuteAsync("DELETE FROM api_keys WHERE id = @id", new { id }, ct);
        Changed?.Invoke();
    }

    public Task TouchAsync(int id, DateTime utc, CancellationToken ct = default) =>
        db.ExecuteAsync("UPDATE api_keys SET last_used_utc = @utc WHERE id = @id", new { id, utc }, ct);
}
