using System.Security.Cryptography;

namespace Kingshot_Utils.Secrets;

/// <summary>
/// The site's master key (<c>Secrets:MasterKey</c>, base64 of at least 32 bytes). It encrypts the Data Protection key ring,
/// which in turn protects every stored secret, so a database dump alone decrypts nothing. Required in every environment.
/// </summary>
public sealed class MasterKey
{
    public const int MinBytes = 32;
    private readonly byte[] _bytes;

    private MasterKey(byte[] bytes) => _bytes = bytes;

    /// <summary>The derived 32-byte AES key (HKDF-SHA256 of the configured bytes), not the configured value itself.</summary>
    public ReadOnlySpan<byte> Bytes => _bytes;

    public static MasterKey FromConfiguration(IConfiguration configuration)
    {
        var raw = configuration["Secrets:MasterKey"];
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException("Secrets:MasterKey is not set. " + SetupHelp);
        }

        var bytes = new byte[raw.Length];
        if (!Convert.TryFromBase64String(raw.Trim(), bytes, out var written))
        {
            throw new InvalidOperationException("Secrets:MasterKey is not valid base64. " + SetupHelp);
        }

        if (written < MinBytes)
        {
            throw new InvalidOperationException($"Secrets:MasterKey must be at least {MinBytes} bytes (got {written}). " + SetupHelp);
        }

        // AES-GCM takes only 16/24/32-byte keys; derive a fixed 32-byte key so any length >= 32 works.
        var derived = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            bytes.AsSpan(0, written).ToArray(),
            32,
            info: System.Text.Encoding.UTF8.GetBytes("KingshotUtils.MasterKey.v1")
        );
        return new MasterKey(derived);
    }

    private const string SetupHelp =
        "Generate one with PowerShell: [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)) or openssl rand -base64 32, "
        + "then set it: dotnet user-secrets set \"Secrets:MasterKey\" \"<base64>\" --project Kingshot-Utils "
        + "(in Docker: SECRETS_MASTER_KEY in .env). Keep a backup: losing it means re-entering stored keys in admin.";
}
