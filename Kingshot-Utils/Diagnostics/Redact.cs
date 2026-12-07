using System.Text.RegularExpressions;

namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// Hides secret values in free text before it is stored: key/token/password parameters, bearer, basic and token credentials,
/// and the user and password in a URL. Every pattern has a match timeout; if one trips, the whole text is replaced by a fixed
/// placeholder (never the unredacted text), so a hostile or huge message can neither leak nor stall the caller.
/// </summary>
public static partial class Redact
{
    /// <summary>What <see cref="Text"/> returns when a pattern times out.</summary>
    public const string TimedOut = "[text hidden: too long to check for secrets]";

    private const int TimeoutMs = 250;

    [GeneratedRegex(@"(?<![A-Za-z0-9])(api_key|apikey|access_token|refresh_token|client_secret|token|key|password|pass|secret)=[^&\s""']+", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex SecretParam();

    [GeneratedRegex(@"\bBearer\s+[^\s""']+", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex BearerToken();

    /// <summary>Everything between <c>scheme://</c> and the last <c>@</c> of the authority (no slash, so a later "@" in the path is left alone).</summary>
    [GeneratedRegex(@"\b(\w+://)[^\s/?#""']{0,200}@", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex UrlCredentials();

    /// <summary>A password that contains a slash: <c>scheme://user:pa/ss@host</c>. A numeric port followed by a path is not a password.</summary>
    [GeneratedRegex(@"\b(\w+://)[^\s/@?#:""']{0,100}:(?!\d{1,5}(?:/|$|\s))[^\s?#""']{0,200}@", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex UrlSlashPassword();

    /// <summary>An Authorization header carrying Basic, Token or Digest credentials.</summary>
    [GeneratedRegex(@"(\bAuthorization\s{0,8}[:=]\s{0,8}(?:Basic|Token|Digest)\s{1,8})[^\s"",';]+", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex AuthHeader();

    /// <summary>A bare "Basic" value, only when it looks like base64 (a digit, + / =, or a lower-case letter followed by a capital).</summary>
    [GeneratedRegex(@"\bBasic\s{1,8}(?-i:(?=[A-Za-z0-9+/]*(?:[0-9+/=]|[a-z][A-Z])))[A-Za-z0-9+/]{6,}={0,2}", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex BasicAuth();

    /// <summary>JSON (also escaped) and header forms: <c>"apiKey":"…"</c>, <c>{\"apiKey\":\"…\"}</c>, <c>X-Api-Key: …</c>.</summary>
    [GeneratedRegex(
        @"([""']?\b(?:x-api-key|api[_-]?key|access[_-]?token|refresh[_-]?token|client[_-]?secret|token|password|secret)(?:\\?[""'])?\s{0,8}:\s{0,8})(?:\\?""[^""]*""|'[^']*'|[^\s,;}""']+)",
        RegexOptions.IgnoreCase,
        TimeoutMs
    )]
    private static partial Regex KeyValue();

    public static string Text(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text ?? "";
        try
        {
            var hidden = SensitivePaths.Redact(text)!;
            hidden = SecretParam().Replace(hidden, m => m.Groups[1].Value + "=***");
            hidden = BearerToken().Replace(hidden, "Bearer ***");
            hidden = UrlCredentials().Replace(hidden, "$1***@");
            hidden = UrlSlashPassword().Replace(hidden, "$1***@");
            hidden = AuthHeader().Replace(hidden, "$1***");
            hidden = BasicAuth().Replace(hidden, "Basic ***");
            return KeyValue().Replace(hidden, "$1***");
        }
        catch (RegexMatchTimeoutException)
        {
            return TimedOut;
        }
    }
}
