using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kingshot_Utils.Features.Notifications.Push;

namespace Kingshot_Utils.Tests.Notifications.Push;

/// <summary>The in-house web push crypto against the worked example of RFC 8291 appendix A, and the VAPID token (RFC 8292). No database.</summary>
public sealed class WebPushCryptoTests
{
    // RFC 8291 appendix A.
    private const string Plaintext = "When I grow up, I want to be a watermelon";
    private const string AsPrivate = "yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw";
    private const string AsPublic = "BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8";
    private const string UaPublic = "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4";
    private const string AuthSecret = "BTBZMqHH6r4Tts7J_aSIgg";
    private const string Salt = "DGv6ra1nlYgDCS1FRnbzlw";
    private const string Expected =
        "DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN";

    private static ECDiffieHellman ServerKey()
    {
        var pub = WebPushCrypto.FromBase64Url(AsPublic)!;
        return ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                D = WebPushCrypto.FromBase64Url(AsPrivate),
                Q = new ECPoint { X = pub[1..33], Y = pub[33..65] },
            }
        );
    }

    [Fact]
    public void Encryption_matches_the_worked_example_of_RFC_8291()
    {
        using var key = ServerKey();
        var body = WebPushCrypto.Encrypt(Encoding.UTF8.GetBytes(Plaintext), WebPushCrypto.FromBase64Url(UaPublic)!, WebPushCrypto.FromBase64Url(AuthSecret)!, key, WebPushCrypto.FromBase64Url(Salt)!);
        Assert.Equal(Expected, WebPushCrypto.ToBase64Url(body));
    }

    [Fact]
    public void A_message_for_a_browser_can_be_opened_with_the_browsers_key()
    {
        using var browser = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var uaPublic = WebPushCrypto.PublicPoint(browser);
        var auth = RandomNumberGenerator.GetBytes(16);
        var body = WebPushCrypto.Encrypt("hello"u8, uaPublic, auth);

        // Header: salt(16) rs(4) idlen(1) keyid(65), then the record.
        Assert.Equal(16 + 4 + 1 + 65, body.Length - (5 + 16 + 1)); // 5 plaintext bytes + delimiter + 16 tag
        Assert.Equal(65, body[20]);
        var asPublic = body[21..86];
        using var server = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = asPublic[1..33], Y = asPublic[33..65] } });
        var shared = browser.DeriveRawSecretAgreement(server.PublicKey);
        var salt = body[..16];
        var prkKey = HKDF.Extract(HashAlgorithmName.SHA256, shared, auth);
        var ikm = HKDF.Expand(HashAlgorithmName.SHA256, prkKey, 32, [.. Encoding.ASCII.GetBytes("WebPush: info\0"), .. uaPublic, .. asPublic]);
        var prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
        var cek = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        var nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));
        var record = body[86..];
        var plain = new byte[record.Length - 16];
        using var aes = new AesGcm(cek, 16);
        aes.Decrypt(nonce, record.AsSpan(0, plain.Length), record.AsSpan(plain.Length), plain);
        Assert.Equal("hello", Encoding.UTF8.GetString(plain[..^1]));
        Assert.Equal(2, plain[^1]);
    }

    [Fact]
    public void A_bad_browser_key_or_secret_is_refused()
    {
        var good = WebPushCrypto.FromBase64Url(UaPublic)!;
        Assert.Throws<ArgumentException>(() => WebPushCrypto.Encrypt("x"u8, good[..64], new byte[16]));
        Assert.Throws<ArgumentException>(() => WebPushCrypto.Encrypt("x"u8, good, new byte[15]));
        Assert.Throws<ArgumentException>(() => WebPushCrypto.Encrypt(new byte[WebPushCrypto.MaxPlaintext + 1], good, new byte[16]));
    }

    [Fact]
    public void Generated_vapid_keys_sign_a_token_the_public_key_verifies()
    {
        var (pub, priv) = WebPushCrypto.GenerateVapidKeys();
        Assert.Equal(65, WebPushCrypto.FromBase64Url(pub)!.Length);
        Assert.Equal(32, WebPushCrypto.FromBase64Url(priv)!.Length);
        Assert.True(WebPushCrypto.VapidKeysMatch(pub, priv));

        var expires = new DateTimeOffset(2026, 12, 11, 0, 0, 0, TimeSpan.Zero);
        var jwt = WebPushCrypto.VapidJwt("https://fcm.googleapis.com", expires, "mailto:owner@example.test", pub, priv);
        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        Assert.Equal("""{"typ":"JWT","alg":"ES256"}""", Encoding.UTF8.GetString(WebPushCrypto.FromBase64Url(parts[0])!));
        using var claims = JsonDocument.Parse(WebPushCrypto.FromBase64Url(parts[1])!);
        Assert.Equal("https://fcm.googleapis.com", claims.RootElement.GetProperty("aud").GetString());
        Assert.Equal(expires.ToUnixTimeSeconds(), claims.RootElement.GetProperty("exp").GetInt64());
        Assert.Equal("mailto:owner@example.test", claims.RootElement.GetProperty("sub").GetString());
        Assert.Equal(64, WebPushCrypto.FromBase64Url(parts[2])!.Length); // r || s, the JWS form
        Assert.True(WebPushCrypto.VerifyJwt(jwt, pub));
        Assert.False(WebPushCrypto.VerifyJwt(jwt, WebPushCrypto.GenerateVapidKeys().PublicKey));
    }

    [Fact]
    public void A_private_key_that_belongs_to_another_public_key_is_not_a_pair()
    {
        var (pubA, _) = WebPushCrypto.GenerateVapidKeys();
        var (_, privB) = WebPushCrypto.GenerateVapidKeys();
        Assert.False(WebPushCrypto.VapidKeysMatch(pubA, privB));
        Assert.False(WebPushCrypto.VapidKeysMatch("", ""));
        Assert.False(WebPushCrypto.VapidKeysMatch("not base64!", "nope"));
    }

    [Fact]
    public void The_fingerprint_is_16_hex_characters_and_changes_with_the_key()
    {
        var a = WebPushCrypto.GenerateVapidKeys().PublicKey;
        var b = WebPushCrypto.GenerateVapidKeys().PublicKey;
        Assert.Matches("^[0-9a-f]{16}$", WebPushCrypto.Fingerprint(a));
        Assert.Equal(WebPushCrypto.Fingerprint(a), WebPushCrypto.Fingerprint(a));
        Assert.NotEqual(WebPushCrypto.Fingerprint(a), WebPushCrypto.Fingerprint(b));
    }

    [Fact]
    public void The_audience_is_the_origin_of_the_endpoint()
    {
        Assert.Equal("https://fcm.googleapis.com", WebPushCrypto.Audience(new Uri("https://fcm.googleapis.com/fcm/send/abc")));
        Assert.Equal("https://updates.push.services.mozilla.com", WebPushCrypto.Audience(new Uri("https://updates.push.services.mozilla.com/wpush/v2/xyz")));
    }
}
