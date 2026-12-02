using System.Text.RegularExpressions;

namespace Kingshot_Utils.Diagnostics;

/// <summary>Hides secret values in free text before it is stored: key/token/password parameters, bearer and basic credentials, and the user and password in a URL.</summary>
public static partial class Redact
{
    [GeneratedRegex(@"(?i)\b(api_key|apikey|access_token|refresh_token|token|key|password|pass|secret)=[^&\s""']+")]
    private static partial Regex SecretParam();

    [GeneratedRegex(@"(?i)\bBearer\s+[^\s""']+")]
    private static partial Regex BearerToken();

    /// <summary>Credentials in a URL: <c>scheme://user:pass@host</c>.</summary>
    [GeneratedRegex(@"(?i)\b(\w+://)[^/\s:@]+:[^@\s/]+@")]
    private static partial Regex UrlCredentials();

    /// <summary>A Basic authorization value: always after "Authorization:", otherwise only when it looks like base64 (a digit, + / =, or a lower-case letter followed by a capital).</summary>
    [GeneratedRegex(@"(?i)\bBasic\s+(?:(?<=\bAuthorization\s*[:=]\s*Basic\s+)[^\s""',;]+|(?-i:(?=[A-Za-z0-9+/]*(?:[0-9+/=]|[a-z][A-Z])))[A-Za-z0-9+/]{6,}={0,2})")]
    private static partial Regex BasicAuth();

    /// <summary>JSON and header forms: <c>"apiKey":"…"</c>, <c>X-Api-Key: …</c>.</summary>
    [GeneratedRegex(
        @"(?i)([""']?\b(?:x-api-key|api[_-]?key|access[_-]?token|refresh[_-]?token|client[_-]?secret|token|password|secret)[""']?\s*:\s*)(?:""[^""]*""|'[^']*'|[^\s,;}""']+)"
    )]
    private static partial Regex KeyValue();

    public static string Text(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text ?? "";
        var hidden = SecretParam().Replace(text, m => m.Groups[1].Value + "=***");
        hidden = BearerToken().Replace(hidden, "Bearer ***");
        hidden = UrlCredentials().Replace(hidden, "$1***@");
        hidden = BasicAuth().Replace(hidden, "Basic ***");
        return KeyValue().Replace(hidden, "$1***");
    }
}
