using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kingshot_Utils.Features.Notifications.Push;

/// <summary>
/// The cryptography of web push, in the box (no package): message encryption (RFC 8291 with the <c>aes128gcm</c> coding of RFC 8188,
/// one record) and the VAPID token (RFC 8292, a JWT signed with ES256). Pure: no clock, no network; the callers pass the time.
/// </summary>
public static class WebPushCrypto
{
    public const int PublicKeyLength = 65;
    public const int AuthSecretLength = 16;
    public const int PrivateKeyLength = 32;

    /// <summary>The record size written in the header. A message is always one record, so this only has to be at least the record length.</summary>
    public const int RecordSize = 4096;

    /// <summary>The most plaintext one record can carry: record size minus the 16-byte tag and the one-byte padding delimiter.</summary>
    public const int MaxPlaintext = RecordSize - 16 - 1;

    public static string ToBase64Url(ReadOnlySpan<byte> bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Reads base64url (padding optional; a plain base64 character is accepted too). Null when it is not base64.</summary>
    public static byte[]? FromBase64Url(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        var s = text.Trim().Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        try
        {
            return Convert.FromBase64String(s);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Encrypts <paramref name="plaintext"/> for a browser's subscription with a fresh key and salt.</summary>
    public static byte[] Encrypt(ReadOnlySpan<byte> plaintext, byte[] uaPublic, byte[] authSecret)
    {
        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Encrypt(plaintext, uaPublic, authSecret, ephemeral, RandomNumberGenerator.GetBytes(16));
    }

    /// <summary>The deterministic form (the key pair and salt are given), so the RFC's worked example can be checked.</summary>
    public static byte[] Encrypt(ReadOnlySpan<byte> plaintext, byte[] uaPublic, byte[] authSecret, ECDiffieHellman serverKey, byte[] salt)
    {
        if (plaintext.Length > MaxPlaintext)
            throw new ArgumentException("The message does not fit one record.", nameof(plaintext));
        if (uaPublic.Length != PublicKeyLength || uaPublic[0] != 4)
            throw new ArgumentException("The browser key must be an uncompressed P-256 point.", nameof(uaPublic));
        if (authSecret.Length != AuthSecretLength)
            throw new ArgumentException("The auth secret must be 16 bytes.", nameof(authSecret));

        var asPublic = PublicPoint(serverKey);
        using var ua = ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = uaPublic[1..33], Y = uaPublic[33..65] },
            }
        );
        var shared = serverKey.DeriveRawSecretAgreement(ua.PublicKey);

        // RFC 8291 section 3.4: mix the shared secret with the auth secret, then derive the content key and nonce (RFC 8188).
        var prkKey = HKDF.Extract(HashAlgorithmName.SHA256, shared, authSecret);
        var keyInfo = Concat(Encoding.ASCII.GetBytes("WebPush: info\0"), uaPublic, asPublic);
        var ikm = HKDF.Expand(HashAlgorithmName.SHA256, prkKey, 32, keyInfo);
        var prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
        var cek = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        var nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));

        // The last (only) record ends with the delimiter 0x02.
        var padded = new byte[plaintext.Length + 1];
        plaintext.CopyTo(padded);
        padded[^1] = 2;
        var cipher = new byte[padded.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(cek, 16))
            aes.Encrypt(nonce, padded, cipher, tag);

        // Header: salt, record size, key id length, key id (our public key); then the record.
        var body = new byte[16 + 4 + 1 + asPublic.Length + cipher.Length + tag.Length];
        salt.CopyTo(body, 0);
        body[16] = (byte)((RecordSize >> 24) & 0xFF);
        body[17] = (byte)((RecordSize >> 16) & 0xFF);
        body[18] = (byte)((RecordSize >> 8) & 0xFF);
        body[19] = (byte)(RecordSize & 0xFF);
        body[20] = (byte)asPublic.Length;
        asPublic.CopyTo(body, 21);
        var at = 21 + asPublic.Length;
        cipher.CopyTo(body, at);
        tag.CopyTo(body, at + cipher.Length);
        return body;
    }

    /// <summary>The uncompressed point (<c>0x04 || X || Y</c>, 65 bytes) of a key.</summary>
    public static byte[] PublicPoint(ECDiffieHellman key)
    {
        var q = key.ExportParameters(false).Q;
        return Concat([4], q.X!, q.Y!);
    }

    /// <summary>A new VAPID key pair: the private scalar and the public point, each as base64url.</summary>
    public static (string PublicKey, string PrivateKey) GenerateVapidKeys()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = key.ExportParameters(true);
        return (ToBase64Url(Concat([4], p.Q.X!, p.Q.Y!)), ToBase64Url(p.D!));
    }

    /// <summary>Whether the private scalar and the public point are well formed and belong together.</summary>
    public static bool VapidKeysMatch(string publicKey, string privateKey)
    {
        try
        {
            using var key = ImportSigner(publicKey, privateKey);
            if (key is null)
                return false;
            // A private scalar that does not belong to the public point signs something the public key cannot verify.
            return VerifyJwt(VapidJwt("https://example.test", DateTimeOffset.UnixEpoch, "mailto:check@example.test", publicKey, privateKey), publicKey);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>First 16 hex characters of the SHA-256 of the public key: names which key a subscription was made for.</summary>
    public static string Fingerprint(string publicKey) =>
        Convert.ToHexStringLower(SHA256.HashData(FromBase64Url(publicKey) ?? Encoding.UTF8.GetBytes(publicKey)))[..16];

    /// <summary>The scheme and host (with a port that is not the default) of an endpoint: the VAPID <c>aud</c> claim.</summary>
    public static string Audience(Uri endpoint) => endpoint.GetLeftPart(UriPartial.Authority);

    /// <summary>
    /// The VAPID token (RFC 8292): <c>{"typ":"JWT","alg":"ES256"}.{"aud","exp","sub"}.signature</c>. The signature is the plain
    /// 64-byte r||s form that JWS wants, which is what <see cref="ECDsa.SignData(byte[], HashAlgorithmName)"/> returns by default.
    /// </summary>
    public static string VapidJwt(string audience, DateTimeOffset expires, string subject, string publicKey, string privateKey)
    {
        using var signer = ImportSigner(publicKey, privateKey) ?? throw new CryptographicException("The VAPID keys are not valid.");
        var header = ToBase64Url(Encoding.UTF8.GetBytes("""{"typ":"JWT","alg":"ES256"}"""));
        var claims = ToBase64Url(
            JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["aud"] = audience, ["exp"] = expires.ToUnixTimeSeconds(), ["sub"] = subject })
        );
        var signature = signer.SignData(Encoding.ASCII.GetBytes(header + "." + claims), HashAlgorithmName.SHA256);
        return header + "." + claims + "." + ToBase64Url(signature);
    }

    /// <summary>Checks a token against a public key (used by tests and by the admin "check keys" step).</summary>
    public static bool VerifyJwt(string jwt, string publicKey)
    {
        var parts = jwt.Split('.');
        var point = FromBase64Url(publicKey);
        var signature = FromBase64Url(parts.Length == 3 ? parts[2] : null);
        if (point is not { Length: PublicKeyLength } || signature is null)
            return false;
        using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[1..33], Y = point[33..65] } });
        return key.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), signature, HashAlgorithmName.SHA256);
    }

    private static ECDsa? ImportSigner(string publicKey, string privateKey)
    {
        var point = FromBase64Url(publicKey);
        var d = FromBase64Url(privateKey);
        if (point is not { Length: PublicKeyLength } || point[0] != 4 || d is not { Length: PrivateKeyLength })
            return null;
        return ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = d, Q = new ECPoint { X = point[1..33], Y = point[33..65] } });
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var at = 0;
        foreach (var p in parts)
        {
            p.CopyTo(result, at);
            at += p.Length;
        }

        return result;
    }
}
