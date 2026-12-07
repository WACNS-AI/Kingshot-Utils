using Kingshot_Utils.Data;
using Kingshot_Utils.Secrets;

namespace Kingshot_Utils.Features.Accounts;

public static class AuthProviders
{
    public const string Google = "Google";
    public const string Discord = "Discord";
    public const string Facebook = "Facebook";

    public static IReadOnlyList<string> All { get; } = [Google, Discord, Facebook];

    public static bool IsKnown(string? provider) => All.Contains(provider ?? "", StringComparer.Ordinal);
}

public sealed record AuthProviderConfig(string Provider, bool Enabled, string? ClientId, bool HasSecret);

/// <summary>
/// Sign-in provider credentials and on/off switches, edited in admin. Client secrets are stored encrypted and never leave
/// <see cref="GetCredentials"/>. Reads come from an in-memory cache that <see cref="LoadAsync"/> fills at startup and every write refreshes.
/// </summary>
public sealed class AuthProviderStore(IMySqlDb db, ISecretProtector protector, IConfiguration config)
{
    private sealed class Row
    {
        public string Provider { get; set; } = "";
        public bool Enabled { get; set; }
        public string? ClientId { get; set; }
        public string? EncryptedSecret { get; set; }
    }

    private sealed record Entry(AuthProviderConfig Config, string? Secret);

    private volatile IReadOnlyDictionary<string, Entry> _cache = Empty();

    private static Dictionary<string, Entry> Empty() =>
        AuthProviders.All.ToDictionary(p => p, p => new Entry(new AuthProviderConfig(p, false, null, false), null), StringComparer.Ordinal);

    /// <summary>Raised after a provider's stored settings changed; the argument is the provider name.</summary>
    public event Action<string>? Changed;

    public IReadOnlyList<AuthProviderConfig> GetAll() => AuthProviders.All.Select(p => _cache[p].Config).ToList();

    public bool IsEnabled(string provider) => _cache.TryGetValue(provider, out var e) && e.Config.Enabled;

    public (string ClientId, string Secret)? GetCredentials(string provider) =>
        _cache.TryGetValue(provider, out var e) && !string.IsNullOrEmpty(e.Config.ClientId) && !string.IsNullOrEmpty(e.Secret)
            ? (e.Config.ClientId, e.Secret)
            : null;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<Row>(
            "SELECT provider AS Provider, enabled AS Enabled, client_id AS ClientId, encrypted_secret AS EncryptedSecret FROM auth_providers",
            ct: ct
        );
        var map = Empty();
        foreach (var row in rows)
        {
            if (!map.ContainsKey(row.Provider))
                continue;
            var secret = row.EncryptedSecret is null ? null : protector.Unprotect(SecretPurposes.OAuthClientSecret, row.EncryptedSecret);
            var clientId = string.IsNullOrEmpty(row.ClientId) ? null : row.ClientId;
            // A secret that can no longer be decrypted counts as unset, so a provider cannot stay enabled on a dead credential.
            var usable = clientId is not null && secret is not null;
            map[row.Provider] = new Entry(
                new AuthProviderConfig(row.Provider, row.Enabled && usable, clientId, secret is not null),
                secret
            );
        }

        _cache = map;
    }

    public async Task SaveAsync(string provider, string clientId, string? newSecret, CancellationToken ct = default)
    {
        RequireKnown(provider);
        var enc = string.IsNullOrEmpty(newSecret) ? null : protector.Protect(SecretPurposes.OAuthClientSecret, newSecret);
        await db.ExecuteAsync(
            """
            INSERT INTO auth_providers (provider, enabled, client_id, encrypted_secret, updated_utc)
            VALUES (@provider, 0, @clientId, @enc, UTC_TIMESTAMP(6)) AS n
            ON DUPLICATE KEY UPDATE client_id = n.client_id,
                encrypted_secret = COALESCE(n.encrypted_secret, auth_providers.encrypted_secret),
                updated_utc = n.updated_utc
            """,
            new
            {
                provider,
                clientId = clientId.Trim(),
                enc,
            },
            ct
        );
        await LoadAsync(ct);
        Changed?.Invoke(provider);
    }

    /// <summary>Returns false (and changes nothing) when enabling a provider that has no client ID or secret.</summary>
    public async Task<bool> SetEnabledAsync(string provider, bool enabled, CancellationToken ct = default)
    {
        RequireKnown(provider);
        if (enabled && GetCredentials(provider) is null)
            return false;
        await db.ExecuteAsync(
            "UPDATE auth_providers SET enabled = @enabled, updated_utc = UTC_TIMESTAMP(6) WHERE provider = @provider",
            new { provider, enabled },
            ct
        );
        await LoadAsync(ct);
        Changed?.Invoke(provider);
        return true;
    }

    /// <summary>Accounts that have this provider linked, no other linked provider and no password: turning it off locks them out.</summary>
    public async Task<int> CountUsersOnlyReachableThroughAsync(string provider, CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<int>(
            """
            SELECT COUNT(*) FROM users u
            WHERE NOT EXISTS (SELECT 1 FROM user_passwords p WHERE p.user_id = u.id AND p.password_hash IS NOT NULL)
              AND EXISTS (SELECT 1 FROM user_logins l WHERE l.user_id = u.id AND l.provider = @provider)
              AND NOT EXISTS (SELECT 1 FROM user_logins l WHERE l.user_id = u.id AND l.provider <> @provider)
            """,
            new { provider },
            ct
        );

    /// <summary>One-time move of <c>Authentication:{Provider}:ClientId/ClientSecret</c> into the table. Imported providers stay disabled.</summary>
    public async Task ImportFromConfigurationAsync(CancellationToken ct = default)
    {
        var imported = false;
        foreach (var provider in AuthProviders.All)
        {
            var id = config[$"Authentication:{provider}:ClientId"]?.Trim();
            var secret = config[$"Authentication:{provider}:ClientSecret"]?.Trim();
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(secret))
                continue;
            var rows = await db.ExecuteAsync(
                "INSERT IGNORE INTO auth_providers (provider, enabled, client_id, encrypted_secret, updated_utc) VALUES (@provider, 0, @id, @enc, UTC_TIMESTAMP(6))",
                new
                {
                    provider,
                    id,
                    enc = protector.Protect(SecretPurposes.OAuthClientSecret, secret),
                },
                ct
            );
            imported |= rows > 0;
        }

        if (imported)
            await LoadAsync(ct);
    }

    private static void RequireKnown(string provider)
    {
        if (!AuthProviders.IsKnown(provider))
            throw new ArgumentException("Unknown provider.", nameof(provider));
    }
}
