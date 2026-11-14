using System.Security.Cryptography;
using System.Text;
using Kingshot_Utils.Data;
using Microsoft.AspNetCore.Identity;

namespace Kingshot_Utils.Admin;

/// <summary>
/// Owner password. A hash stored in the database (set through <see cref="ChangePasswordAsync"/>) takes precedence;
/// until one exists the password from <c>Admin:InitialPassword</c> is accepted.
/// </summary>
public sealed class AdminCredentialService(IMySqlDb db, IConfiguration config)
{
    public const int MinPasswordLength = 10;

    private static readonly PasswordHasher<object> Hasher = new();

    private string? InitialPassword => config["Admin:InitialPassword"] is { Length: > 0 } p ? p : null;

    private Task<string?> StoredHashAsync(CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync<string>("SELECT password_hash FROM admin_credentials WHERE id = 1", ct: ct);

    public async Task<bool> IsConfiguredAsync(CancellationToken ct = default) =>
        InitialPassword is not null || !string.IsNullOrEmpty(await StoredHashAsync(ct));

    public async Task<bool> VerifyAsync(string password, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(password))
        {
            return false;
        }

        var hash = await StoredHashAsync(ct);
        if (!string.IsNullOrEmpty(hash))
        {
            return Hasher.VerifyHashedPassword(null!, hash, password) != PasswordVerificationResult.Failed;
        }

        if (InitialPassword is not { } initial)
        {
            return false;
        }

        // FixedTimeEquals returns early on a length mismatch, so compare fixed-size digests instead.
        var given = SHA256.HashData(Encoding.UTF8.GetBytes(password));
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(initial));
        return CryptographicOperations.FixedTimeEquals(given, expected);
    }

    public async Task<bool> ChangePasswordAsync(string current, string next, CancellationToken ct = default)
    {
        if (next is null || next.Length < MinPasswordLength || !await VerifyAsync(current, ct))
        {
            return false;
        }

        await db.ExecuteAsync(
            """
            INSERT INTO admin_credentials (id, password_hash, updated_utc) VALUES (1, @hash, @now) AS new
            ON DUPLICATE KEY UPDATE password_hash = new.password_hash, updated_utc = new.updated_utc
            """,
            new { hash = Hasher.HashPassword(null!, next), now = DateTime.UtcNow },
            ct
        );
        return true;
    }
}
