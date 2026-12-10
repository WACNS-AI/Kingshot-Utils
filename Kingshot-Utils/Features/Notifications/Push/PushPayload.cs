using System.Text;
using System.Text.Json;

namespace Kingshot_Utils.Features.Notifications.Push;

/// <summary>The encrypted body of a push (spec 6.8): <c>{title, body, url, tag, lang, dir, icon, badge, ts}</c>, at most 3.5 KB.</summary>
public static class PushPayload
{
    public const int MaxBytes = 3584;
    public const string Icon = "/img/k/icon-192.png";
    public const string Badge = "/img/k/icon-192.png";

    public static byte[] Build(RenderedMessage m, DateTimeOffset now)
    {
        var title = m.Title;
        var body = m.Body;
        var bytes = Serialize(title, body, m, now);
        // Titles and bodies are cut to the channel's limits before they get here; this is the last guard against a long address or tag.
        while (bytes.Length > MaxBytes && body.Length > 0)
        {
            body = body[..(body.Length / 2)];
            bytes = Serialize(title, body, m, now);
        }

        return bytes;
    }

    private static byte[] Serialize(string title, string body, RenderedMessage m, DateTimeOffset now) =>
        JsonSerializer.SerializeToUtf8Bytes(
            new Dictionary<string, object?>
            {
                ["title"] = title,
                ["body"] = body,
                ["url"] = SafeUrl(m.Url),
                ["tag"] = m.Tag,
                ["lang"] = m.Culture,
                ["dir"] = m.IsRtl ? "rtl" : "ltr",
                ["icon"] = Icon,
                ["badge"] = Badge,
                ["ts"] = now.ToUnixTimeMilliseconds(),
            }
        );

    /// <summary>A site-relative address only; anything else opens the home page.</summary>
    public static string SafeUrl(string? url) =>
        url is { Length: > 0 and <= 500 } && url[0] == '/' && !url.StartsWith("//", StringComparison.Ordinal) && !url.Contains('\\') ? url : "/";

    /// <summary>The <c>Topic</c> header: 32 characters or fewer from the URL-safe alphabet, derived from the tag so a repeat replaces the older message.</summary>
    public static string? Topic(string? tag) =>
        string.IsNullOrEmpty(tag) ? null : WebPushCrypto.ToBase64Url(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(tag)))[..22];
}
