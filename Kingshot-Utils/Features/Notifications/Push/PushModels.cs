namespace Kingshot_Utils.Features.Notifications.Push;

/// <summary>One browser subscription ready to post to: the endpoint and the two keys, decrypted.</summary>
public sealed record PushTarget(long Id, string Endpoint, string P256dh, string Auth);

/// <summary>What the sender posts: the encrypted-to-be payload and the delivery hints (spec 6.8).</summary>
public sealed record PushRequest(PushTarget To, byte[] Payload, int TtlSeconds, string Urgency, string? Topic);

/// <summary>A device as the Notifications page lists it. <see cref="Stale"/>: made for an older VAPID key, so it receives nothing until the browser subscribes again.</summary>
public sealed record PushDevice(long Id, string? Label, DateTime CreatedUtc, DateTime? LastOkUtc, bool Stale);

/// <summary>Posts one message to one browser. Behind an interface so tests use a fake; the real one is <see cref="WebPushSender"/>.</summary>
public interface IWebPushSender
{
    Task<SendResult> SendAsync(PushRequest request, CancellationToken ct);
}

/// <summary>The VAPID pair in use: the public point and private scalar (base64url) and the public key's fingerprint.</summary>
public sealed record VapidKeys(string PublicKey, string PrivateKey, string Fingerprint);
