using System.Security.Claims;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Search;

namespace Kingshot_Utils.Features.FeatureUse;

/// <summary>
/// Turns a request into the three closed-set labels a counter row keeps: the feature (a <see cref="PageCatalog"/> row key), the role and the
/// week. A path that matches no catalog row has no feature and is not counted, so a player id or a kingdom number in an address can never
/// become a label.
/// </summary>
public static class FeatureUseClassifier
{
    public const string Guest = "guest";
    public const string User = "user";
    public const string Manager = "manager";
    public const string Owner = "owner";

    /// <summary>Every role a row can carry, in the order the admin page lists them.</summary>
    public static readonly IReadOnlyList<string> RoleNames = [Guest, User, Manager, Owner];

    private sealed record Pattern(string[] Segments, string Key, int Wildcards);

    /// <summary>
    /// Rows whose catalog link opens one example of a family of pages: the address that family shares. The boards row links to
    /// <c>/kingdoms/{kid}/boards/personal_power</c>, but every board (<c>/kingdoms/{kid}/boards/kills</c>) is the Boards page.
    /// </summary>
    private static readonly Dictionary<string, string> FamilyAddress = new(StringComparer.Ordinal)
    {
        ["boards"] = "/kingdoms/{kid}/boards",
    };

    private static readonly Pattern[] Patterns = PageCatalog.Rows.Select(r => ToPattern(r.Key, FamilyAddress.GetValueOrDefault(r.Key, r.Href))).ToArray();

    private static Pattern ToPattern(string key, string href)
    {
        var segments = Split(href);
        return new Pattern(segments, key, segments.Count(IsWildcard));
    }

    private static bool IsWildcard(string segment) => segment.Length > 1 && segment[0] == '{' && segment[^1] == '}';

    private static string[] Split(string path)
    {
        var cut = path.AsSpan().IndexOfAny('?', '#');
        var bare = cut < 0 ? path : path[..cut];
        return bare.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static bool Matches(Pattern pattern, string[] path, int length)
    {
        for (var i = 0; i < length; i++)
        {
            if (!IsWildcard(pattern.Segments[i]) && !string.Equals(pattern.Segments[i], path[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    /// <summary>
    /// The catalog row key of the page <paramref name="path"/> belongs to, or null. An exact match wins (the one with the fewest wildcards);
    /// otherwise the longest row address the path continues (<c>/admin/changelog/5</c> is the Changelog page). The home address <c>/</c> matches
    /// only itself.
    /// </summary>
    public static string? Feature(string? path)
    {
        var segments = Split(path ?? "");
        Pattern? best = null;
        var bestExact = false;
        foreach (var pattern in Patterns)
        {
            var exact = pattern.Segments.Length == segments.Length;
            if (!exact && (pattern.Segments.Length == 0 || pattern.Segments.Length > segments.Length))
                continue;
            if (!Matches(pattern, segments, pattern.Segments.Length))
                continue;
            var better =
                best is null
                || (exact && !bestExact)
                || (exact == bestExact && pattern.Segments.Length > best.Segments.Length)
                || (exact == bestExact && pattern.Segments.Length == best.Segments.Length && pattern.Wildcards < best.Wildcards);
            if (better)
            {
                best = pattern;
                bestExact = exact;
            }
        }

        return best?.Key;
    }

    /// <summary>The caller's role: owner (the admin sign-in or the owner role), manager, signed-in user or guest.</summary>
    public static string Role(ClaimsPrincipal? principal)
    {
        if (principal is null)
            return Guest;
        var identities = principal.Identities.Where(i => i.IsAuthenticated).ToList();
        if (identities.Count == 0)
            return Guest;
        if (identities.Any(i => i.AuthenticationType == AdminAuth.Scheme || i.HasClaim(i.RoleClaimType, Roles.Owner)))
            return Owner;
        if (identities.Any(i => i.HasClaim(i.RoleClaimType, Roles.Manager)))
            return Manager;
        return User;
    }

    /// <summary>The Monday (UTC) of the week <paramref name="utc"/> falls in.</summary>
    public static DateOnly WeekStart(DateTime utc)
    {
        var day = DateOnly.FromDateTime(utc);
        return day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
    }
}
