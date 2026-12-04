namespace Kingshot_Utils.Features.GiftCodes.Sources;

/// <summary>
/// The parts of a robots.txt file this site obeys: the group for its own token, or else the <c>*</c> group, with the
/// longest matching Allow/Disallow rule winning (Allow on a tie). <c>*</c> inside a rule and a closing <c>$</c> are
/// understood. Anything unreadable allows.
/// </summary>
public sealed class RobotsRules
{
    private readonly IReadOnlyList<(bool Allow, string Pattern)> _rules;

    private RobotsRules(IReadOnlyList<(bool Allow, string Pattern)> rules) => _rules = rules;

    public static RobotsRules AllowAll { get; } = new([]);

    public static RobotsRules Parse(string? text, string userAgentToken)
    {
        if (string.IsNullOrWhiteSpace(text))
            return AllowAll;

        var groups = new List<(List<string> Agents, List<(bool, string)> Rules)>();
        List<string>? agents = null;
        List<(bool, string)>? rules = null;
        var lastWasAgent = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw;
            var hash = line.IndexOf('#');
            if (hash >= 0)
                line = line[..hash];
            var colon = line.IndexOf(':');
            if (colon < 0)
                continue;
            var field = line[..colon].Trim().ToLowerInvariant();
            var value = line[(colon + 1)..].Trim();
            if (field == "user-agent")
            {
                if (!lastWasAgent || agents is null)
                {
                    agents = [];
                    rules = [];
                    groups.Add((agents, rules));
                }

                agents.Add(value.ToLowerInvariant());
                lastWasAgent = true;
                continue;
            }

            lastWasAgent = false;
            if (rules is null)
                continue;
            if (field == "disallow" && value.Length > 0)
                rules.Add((false, value));
            else if (field == "allow" && value.Length > 0)
                rules.Add((true, value));
        }

        var token = userAgentToken.ToLowerInvariant();
        var mine = groups.Where(g => g.Agents.Any(a => a != "*" && token.StartsWith(a, StringComparison.Ordinal))).ToList();
        if (mine.Count == 0)
            mine = groups.Where(g => g.Agents.Contains("*")).ToList();
        return new RobotsRules(mine.SelectMany(g => g.Rules).ToList());
    }

    /// <summary>Whether <paramref name="pathAndQuery"/> (starting with '/') may be fetched.</summary>
    public bool IsAllowed(string pathAndQuery)
    {
        var best = -1;
        var allowed = true;
        foreach (var (allow, pattern) in _rules)
        {
            if (!Matches(pattern, pathAndQuery))
                continue;
            var length = pattern.Length;
            if (length > best || length == best && allow)
            {
                best = length;
                allowed = allow;
            }
        }

        return allowed;
    }

    private static bool Matches(string pattern, string path)
    {
        var anchored = pattern.EndsWith('$');
        if (anchored)
            pattern = pattern[..^1];
        var parts = pattern.Split('*');
        var pos = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (i == 0)
            {
                if (!path.StartsWith(part, StringComparison.Ordinal))
                    return false;
                pos = part.Length;
                continue;
            }

            if (anchored && i == parts.Length - 1)
                return path.Length - part.Length >= pos && path.EndsWith(part, StringComparison.Ordinal);

            var at = path.IndexOf(part, pos, StringComparison.Ordinal);
            if (at < 0)
                return false;
            pos = at + part.Length;
        }

        return !anchored || pos == path.Length || parts[^1].Length == 0;
    }
}
