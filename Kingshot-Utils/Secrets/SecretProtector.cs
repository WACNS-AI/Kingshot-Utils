using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Kingshot_Utils.Secrets;

/// <summary>Purpose strings for stored secrets; a value protected for one purpose cannot be read as another.</summary>
public static class SecretPurposes
{
    public const string MightPulseKey = "secret.mightpulse-key";
    public const string OAuthClientSecret = "secret.oauth-client-secret";
    public const string RecaptchaSecret = "secret.recaptcha";
    public const string GiftRedeemProxies = "secret.gift-redeem-proxies";
    public const string Setting = "secret.setting";

    /// <summary>The VAPID private key of web push (S6-4): one purpose per kind of secret, so a leak of one cannot open another.</summary>
    public const string PushVapidPrivate = "secret.push-vapid";

    /// <summary>A browser's push endpoint and keys (S6-4): the endpoint is a bearer capability.</summary>
    public const string PushEndpoint = "secret.push-endpoint";
}

/// <summary>Encrypts secrets (API keys, OAuth client secrets) before they are stored in the database.</summary>
public interface ISecretProtector
{
    string Protect(string purpose, string plaintext);

    /// <summary>Null when the data can't be decrypted (wrong master key, wrong purpose, tampered or malformed).</summary>
    string? Unprotect(string purpose, string protectedText);
}

public sealed class SecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    public string Protect(string purpose, string plaintext) => provider.CreateProtector(purpose).Protect(plaintext);

    public string? Unprotect(string purpose, string protectedText)
    {
        try
        {
            return provider.CreateProtector(purpose).Unprotect(protectedText);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
