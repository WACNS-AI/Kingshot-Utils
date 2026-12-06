using System.Text.RegularExpressions;

namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// Hides the secret that travels in a URL path (a set-password link's token) wherever a path or text containing one is recorded:
/// the request log and its referer, the error log, deadline warnings, <see cref="Redact.Text"/> (so app_log and error details) and
/// the trace's <c>url.path</c>. A timed-out pattern replaces the whole text, never leaving the secret in it.
/// </summary>
public static partial class SensitivePaths
{
    private const int TimeoutMs = 250;
    public const string Mask = "***";

    [GeneratedRegex(@"(/account/set-password/)[^/?#\s""']+", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex SetPasswordToken();

    /// <summary>The path or text with every token replaced by <c>***</c>; null stays null.</summary>
    public static string? Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        try
        {
            return SetPasswordToken().Replace(text, "$1" + Mask);
        }
        catch (RegexMatchTimeoutException)
        {
            return Diagnostics.Redact.TimedOut;
        }
    }
}
