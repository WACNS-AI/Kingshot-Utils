using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications.Push;

/// <summary>
/// Posts an encrypted message to a browser's push service (RFC 8030) signed with the site's VAPID key (RFC 8292). The outgoing client is
/// the named client <see cref="OutgoingClients.Push"/>: no redirects, no request log lines (the address is the secret). Errors carry a
/// short reason only, never the exception text or the address.
/// </summary>
public sealed class WebPushSender(IHttpClientFactory clients, PushKeyService keys, ISettings settings, TimeProvider time) : IWebPushSender
{
    // One signed token per site origin, kept until an hour before it expires (spec 6.8).
    private readonly ConcurrentDictionary<string, (string Jwt, DateTimeOffset RefreshAt)> _tokens = new(StringComparer.Ordinal);

    public async Task<SendResult> SendAsync(PushRequest request, CancellationToken ct)
    {
        var vapid = keys.Current();
        if (vapid is null)
            return new SendResult(SendOutcome.Permanent, "push keys missing");
        var hosts = await settings.GetAsync(NotifySettings.PushAllowedHosts, ct).ConfigureAwait(false);
        // After a restart the log redaction only knows the default hosts until someone subscribes: tell it the owner's list here too.
        PushEndpointRules.SyncRedaction(hosts);
        var maxLength = await settings.GetAsync(NotifySettings.PushMaxEndpointLength, ct).ConfigureAwait(false);
        if (PushEndpointRules.Accept(request.To.Endpoint, hosts, maxLength) is not { } endpoint)
            return new SendResult(SendOutcome.Permanent, "endpoint not allowed");

        byte[] body;
        try
        {
            body = WebPushCrypto.Encrypt(request.Payload, WebPushCrypto.FromBase64Url(request.To.P256dh)!, WebPushCrypto.FromBase64Url(request.To.Auth)!);
        }
        catch (Exception ex) when (ex is ArgumentException or System.Security.Cryptography.CryptographicException or NullReferenceException)
        {
            return new SendResult(SendOutcome.Permanent, "bad subscription keys");
        }

        var jwtHours = await settings.GetAsync(NotifySettings.PushJwtHours, ct).ConfigureAwait(false);
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new ByteArrayContent(body) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        message.Content.Headers.ContentEncoding.Add("aes128gcm");
        message.Headers.TryAddWithoutValidation("Authorization", $"vapid t={Token(endpoint, vapid, jwtHours)}, k={vapid.PublicKey}");
        message.Headers.TryAddWithoutValidation("TTL", request.TtlSeconds.ToString(CultureInfo.InvariantCulture));
        message.Headers.TryAddWithoutValidation("Urgency", request.Urgency);
        if (request.Topic is not null)
            message.Headers.TryAddWithoutValidation("Topic", request.Topic);

        try
        {
            using var response = await clients.CreateClient(OutgoingClients.Push).SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            return Classify(response.StatusCode, response.Headers.RetryAfter, time.GetUtcNow());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new SendResult(SendOutcome.Retry, ex is TaskCanceledException ? "timeout" : "network");
        }
    }

    /// <summary>How an answer of the push service counts (spec 6.6 step 7): 404 and 410 mean the browser removed the subscription.</summary>
    public static SendResult Classify(HttpStatusCode status, RetryConditionHeaderValue? retryAfter, DateTimeOffset now)
    {
        var code = (int)status;
        if (code is >= 200 and < 300)
            return SendResult.Sent;
        if (status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            return new SendResult(SendOutcome.Gone, "subscription gone");
        if (status == HttpStatusCode.TooManyRequests || code >= 500)
        {
            TimeSpan? wait = retryAfter?.Delta ?? (retryAfter?.Date is { } date && date > now ? date - now : null);
            return new SendResult(SendOutcome.Retry, "push service answered " + code.ToString(CultureInfo.InvariantCulture), wait);
        }

        return new SendResult(SendOutcome.Permanent, "push service answered " + code.ToString(CultureInfo.InvariantCulture));
    }

    private string Token(Uri endpoint, VapidKeys vapid, int hours)
    {
        var now = time.GetUtcNow();
        var audience = WebPushCrypto.Audience(endpoint);
        var subject = keys.Subject();
        var cacheKey = vapid.Fingerprint + "|" + subject + "|" + audience;
        if (_tokens.TryGetValue(cacheKey, out var hit) && hit.RefreshAt > now)
            return hit.Jwt;
        var lifetime = TimeSpan.FromHours(Math.Clamp(hours, 1, 24));
        var expires = now + lifetime;
        var jwt = WebPushCrypto.VapidJwt(audience, expires, subject, vapid.PublicKey, vapid.PrivateKey);
        _tokens[cacheKey] = (jwt, lifetime > TimeSpan.FromHours(1) ? expires - TimeSpan.FromHours(1) : now + lifetime / 2);
        return jwt;
    }
}
