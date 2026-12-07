namespace Kingshot_Utils.Features.Events;

/// <summary>Reads the entry cookies (<c>ks_sv_{code}</c>) a browser sends to the sign-up pages.</summary>
public static class SignupCookies
{
    /// <summary>The (event code, token) pairs of the <c>ks_sv_</c> cookies, in cookie order, at most <paramref name="max"/>. Blank codes and tokens are skipped.</summary>
    public static IReadOnlyList<(string Code, string Token)> Entries(IEnumerable<KeyValuePair<string, string>> cookies, int max)
    {
        var prefix = Controllers.SignupsController.CookiePrefix;
        var list = new List<(string, string)>();
        foreach (var (name, value) in cookies)
        {
            if (list.Count >= max)
                break;
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length || string.IsNullOrWhiteSpace(value))
                continue;
            list.Add((name[prefix.Length..], value));
        }
        return list;
    }
}
