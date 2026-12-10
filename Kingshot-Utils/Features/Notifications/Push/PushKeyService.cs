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

    /// <summary>The scheme and host of the last request that reached the Notifications page: the subject when the owner left it empty.</summary>
    public static void RememberOrigin(string origin) => _origin = origin;

    /// <summary>The pair in use, or null when push has no keys (or the stored private key no longer opens or does not match).</summary>
    public VapidKeys? Current()
    {
        var pub = settings.Current(NotifySettings.PushVapidPublic).Trim();
        var stored = settings.Current(NotifySettings.PushVapidPrivate);
        if (pub.Length == 0 || stored.Length == 0)
            return null;
        // The value generated here is encrypted again; a key the owner pasted by hand is the plain base64url scalar.
        var priv = protector.Unprotect(SecretPurposes.PushVapidPrivate, stored) ?? stored;
        return WebPushCrypto.VapidKeysMatch(pub, priv) ? new VapidKeys(pub, priv, WebPushCrypto.Fingerprint(pub)) : null;
    }

    /// <summary>The <c>sub</c> claim: the owner's setting, else the site's own address.</summary>
    public string Subject()
    {
        var configured = settings.Current(NotifySettings.PushVapidSubject).Trim();
        return configured.Length > 0 ? configured : _origin ?? "https://localhost";
    }

    /// <summary>Makes a new pair and stores it. Every device made for the old key becomes stale. Returns the new public key.</summary>
    public async Task<string> GenerateAsync(string? by, string? origin, CancellationToken ct)
    {
        var (pub, priv) = WebPushCrypto.GenerateVapidKeys();
        var wrapped = protector.Protect(SecretPurposes.PushVapidPrivate, priv);
        Check(await settings.SetAsync(NotifySettings.PushVapidPublic.Key, JsonSerializer.Serialize(pub), by, ct));
        Check(await settings.SetAsync(NotifySettings.PushVapidPrivate.Key, JsonSerializer.Serialize(wrapped), by, ct));
        if (origin is not null && settings.Current(NotifySettings.PushVapidSubject).Length == 0)
            RememberOrigin(origin);
        return pub;
    }

    private static void Check(SettingResult result)
    {
        if (!result.Ok)
            throw new InvalidOperationException("Saving the push keys failed: " + result.ErrorKey);
    }
}
