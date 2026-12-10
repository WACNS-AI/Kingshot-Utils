using System.Text.Json;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications.Push;

/// <summary>
/// The site's VAPID pair. The public key is a plain setting (the browser needs it); the private key is a Sensitive setting that holds
/// a value encrypted again with <see cref="SecretPurposes.PushVapidPrivate"/>, so it is never shown, exported, logged or sent to a browser.
/// Nothing is in the repository or in appsettings: the owner generates the pair in admin (or pastes their own).
/// </summary>
public sealed class PushKeyService(ISettings settings, ISecretProtector protector)
{
    private static volatile string? _origin;

    // The last stored pair and what it opened to. Current() runs several times per push, and opening the pair means a decrypt plus
    // an ECDSA sign and verify, so the answer is kept until either stored value changes.
    private sealed record Opened(string Public, string Stored, VapidKeys? Keys);

    private volatile Opened? _opened;

    /// <summary>The scheme and host of a request (used as the subject when the owner left it empty). Only https addresses count.</summary>
    public static void RememberOrigin(string origin)
    {
        if (IsHttpsOrigin(origin))
            _origin = origin;
    }

    private static bool IsHttpsOrigin(string? origin) =>
        origin is not null && origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !origin.Contains("localhost", StringComparison.OrdinalIgnoreCase);

    /// <summary>The pair in use, or null when push has no keys (or the stored private key no longer opens or does not match).</summary>
    public VapidKeys? Current()
    {
        var pub = settings.Current(NotifySettings.PushVapidPublic).Trim();
        var stored = settings.Current(NotifySettings.PushVapidPrivate);
        if (pub.Length == 0 || stored.Length == 0)
            return null;
        if (_opened is { } hit && hit.Public == pub && hit.Stored == stored)
            return hit.Keys;
        // The value generated here is encrypted again; a key the owner pasted by hand is the plain base64url scalar.
        var priv = protector.Unprotect(SecretPurposes.PushVapidPrivate, stored) ?? stored;
        var keys = WebPushCrypto.VapidKeysMatch(pub, priv) ? new VapidKeys(pub, priv, WebPushCrypto.Fingerprint(pub)) : null;
        _opened = new Opened(pub, stored, keys);
        return keys;
    }

    /// <summary>
    /// The <c>sub</c> claim: the owner's setting, else the site's own https address. Generating keys saves that address into the setting,
    /// so a restart does not leave the delivery job without a subject (some push services refuse a message without a reachable one).
    /// </summary>
    public string Subject()
    {
        var configured = settings.Current(NotifySettings.PushVapidSubject).Trim();
        return configured.Length > 0 ? configured : _origin ?? "https://localhost";
    }

    /// <summary>True when the owner set a subject or one is known from a request; false means the admin page warns.</summary>
    public bool HasSubject() => settings.Current(NotifySettings.PushVapidSubject).Trim().Length > 0 || _origin is not null;

    /// <summary>Makes a new pair and stores it. Every device made for the old key becomes stale. Returns the new public key.</summary>
    public async Task<string> GenerateAsync(string? by, string? origin, CancellationToken ct)
    {
        var (pub, priv) = WebPushCrypto.GenerateVapidKeys();
        var wrapped = protector.Protect(SecretPurposes.PushVapidPrivate, priv);
        Check(await settings.SetAsync(NotifySettings.PushVapidPublic.Key, JsonSerializer.Serialize(pub), by, ct));
        Check(await settings.SetAsync(NotifySettings.PushVapidPrivate.Key, JsonSerializer.Serialize(wrapped), by, ct));
        if (IsHttpsOrigin(origin) && settings.Current(NotifySettings.PushVapidSubject).Trim().Length == 0)
        {
            // The site's own address becomes the saved subject (the owner can change it on the same page).
            Check(await settings.SetAsync(NotifySettings.PushVapidSubject.Key, JsonSerializer.Serialize(origin), by, ct));
            RememberOrigin(origin!);
        }

        return pub;
    }

    private static void Check(SettingResult result)
    {
        if (!result.Ok)
            throw new InvalidOperationException("Saving the push keys failed: " + result.ErrorKey);
    }
}
