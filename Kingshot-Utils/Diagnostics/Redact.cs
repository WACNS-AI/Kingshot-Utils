using System.Text.RegularExpressions;

namespace Kingshot_Utils.Diagnostics;

/// <summary>Hides secret values in free text before it is stored: key/token/password parameters and bearer tokens.</summary>
public static partial class Redact
{
    [GeneratedRegex(@"(?i)\b(api_key|apikey|access_token|refresh_token|token|key|password|pass|secret)=[^&\s""']+")]
    private static partial Regex SecretParam();

    [GeneratedRegex(@"(?i)\bBearer\s+[^\s""']+")]
    private static partial Regex BearerToken();

    public static string Text(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text ?? "";
        var hidden = SecretParam().Replace(text, m => m.Groups[1].Value + "=***");
        return BearerToken().Replace(hidden, "Bearer ***");
    }
}
