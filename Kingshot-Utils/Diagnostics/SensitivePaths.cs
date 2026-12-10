using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// Hides the secret that travels in a URL wherever a path or text containing one is recorded: the request log and its referer, the error
/// log, deadline warnings, <see cref="Redact.Text"/> (so app_log and error details) and the trace's <c>url.path</c>. Built in: a set-password
/// link's token, a removal request's status link, a Discord webhook's token (an outgoing path) and a push endpoint (an outgoing URL on a push service). Later features add
/// their own with <see cref="Register"/> (the calendar feed token). A timed-out pattern replaces the whole text, never leaving the secret in it.
/// </summary>
public static partial class SensitivePaths
{
    private const int TimeoutMs = 250;
    public const string Mask = "***";

    /// <summary>The push services a browser may hand us an endpoint of (the default of <c>notify.push.allowed_hosts</c>); subdomains count.</summary>
    public static readonly IReadOnlyList<string> DefaultPushHosts =
        ["fcm.googleapis.com", "updates.push.services.mozilla.com", "push.apple.com", "notify.windows.com"];

    /// <summary>Hosts that receive our webhook posts; their paths carry the token.</summary>
    public static readonly IReadOnlyList<string> DiscordHosts = ["discord.com", "discordapp.com"];

    private sealed record Rule(Regex Pattern, string Replacement);

    [GeneratedRegex(@"(/account/set-password/)[^/?#\s""']+", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex SetPasswordToken();

    /// <summary>The private link of a removal request's status page: whoever holds it can read the status, so it never reaches a log.</summary>
    [GeneratedRegex(@"(/privacy/removal/)[^/?#\s""']+", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex RemovalToken();

    [GeneratedRegex(@"/api/(?:v\d+/)?webhooks/(\d+)/[^/?#\s""']+", RegexOptions.IgnoreCase, TimeoutMs)]
    private static partial Regex DiscordWebhook();

    private static ImmutableArray<Rule> _extra = [];
    private static Rule _pushRule = BuildPushRule(DefaultPushHosts);
    private static ImmutableArray<string> _hiddenHosts = [.. DefaultPushHosts, .. DiscordHosts];

    /// <summary>Adds a pattern whose matches are replaced (<paramref name="replacement"/> may use <c>$1</c>). Safe to call at start-up from any feature.</summary>
    public static void Register(Regex pattern, string replacement)
    {
        if (pattern.MatchTimeout == Regex.InfiniteMatchTimeout)
            throw new ArgumentException("A pattern that runs over every logged line needs a match timeout.", nameof(pattern));
        ImmutableInterlocked.Update(ref _extra, extra => extra.Add(new Rule(pattern, replacement)));
    }

    /// <summary>Sets the push-service hosts whose URLs are hidden (<c>notify.push.allowed_hosts</c>).</summary>
    public static void SetPushHosts(IEnumerable<string> hosts)
    {
        var list = hosts.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim().ToLowerInvariant()).Distinct().ToList();
        _pushRule = BuildPushRule(list);
        _hiddenHosts = [.. list, .. DiscordHosts];
    }

    /// <summary>True for a host whose full URL is a secret (a push service or Discord): outgoing request spans to it are not recorded.</summary>
    public static bool IsSecretHost(Uri? uri)
    {
        if (uri is null)
            return false;
        var host = uri.Host;
        return _hiddenHosts.Any(h => host.Equals(h, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));
    }

    private static Rule BuildPushRule(IReadOnlyList<string> hosts)
    {
        var alternation = hosts.Count == 0 ? "(?!)" : string.Join("|", hosts.Select(Regex.Escape));
        var pattern = new Regex(
            $@"https://(?<host>(?:[a-z0-9-]+\.)*(?:{alternation}))(?::\d+)?/[^\s""'<>]*",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(TimeoutMs)
        );
        return new Rule(pattern, "https://${host}/" + Mask);
    }

    /// <summary>The path or text with every token replaced by <c>***</c>; null stays null.</summary>
    public static string? Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        try
        {
            var result = SetPasswordToken().Replace(text, "$1" + Mask);
            result = RemovalToken().Replace(result, "$1" + Mask);
            result = DiscordWebhook().Replace(result, "/api/webhooks/$1/" + Mask);
            var push = _pushRule;
            result = push.Pattern.Replace(result, push.Replacement);
            foreach (var rule in _extra)
                result = rule.Pattern.Replace(result, rule.Replacement);
            return result;
        }
        catch (RegexMatchTimeoutException)
        {
            return Diagnostics.Redact.TimedOut;
        }
    }
}
