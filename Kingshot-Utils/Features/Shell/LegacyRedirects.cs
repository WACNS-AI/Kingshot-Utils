using System.Globalization;
using Kingshot_Utils.Features.Input;

namespace Kingshot_Utils.Features.Shell;

/// <summary>What the rules need to know besides the request: the two navigation settings (S3 §8).</summary>
/// <param name="Temporary"><c>nav.legacy_redirect_mode</c> is <c>temporary</c>: every "auto" redirect is a 302 instead of a 301.</param>
/// <param name="PlansPageEnabled"><c>nav.plans_page_enabled</c>: while false, <c>/plans</c> goes to <c>/account</c>.</param>
public sealed record LegacyOptions(bool Temporary, bool PlansPageEnabled)
{
    public static LegacyOptions Default { get; } = new(false, false);
}

/// <summary>A legacy request after the exact-path normalisation: lower-case path, one trailing slash cut, query pairs in order.</summary>
public sealed record LegacyRequest(string Path, IReadOnlyList<KeyValuePair<string, string>> Query)
{
    public string? Get(string key) => Query.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>Every pair except the named keys: the "unknown keys are kept" part of the table (so <c>utm_*</c> survive).</summary>
    public List<KeyValuePair<string, string>> Without(params string[] keys) =>
        Query.Where(p => !keys.Contains(p.Key, StringComparer.OrdinalIgnoreCase)).ToList();
}

/// <summary>The answer of a rule: a local address (path and query, no host), the status, and the old pattern for the request log.</summary>
public sealed record LegacyRedirect(string Location, int Status, string Pattern);

/// <summary>
/// One row of the S3 §4.4 table: a pure function from the request to a redirect (or null when the row does not apply to it).
/// <paramref name="TargetProbe"/> is a path that only exists once the sibling PR that owns a pending row's target has shipped;
/// a test fails when a pending row's probe already routes, so the row is moved to <see cref="LegacyRedirects.Active"/> in time.
/// </summary>
public sealed record LegacyRule(string Pattern, Func<LegacyRequest, LegacyOptions, LegacyRedirect?> Apply, string LiveFrom, string? TargetProbe = null);

/// <summary>
/// The old routes that the new navigation moved (S3 §4.4), each answered with a redirect to the page that replaced it.
/// Since S3-c the Intel page searches, so text that used to need the old action's search (a name for the player lookup, an invalid kingdom or
/// alliance form) goes to <c>/intel?q=</c>; only a bad <c>/kvk/go</c> still stays on its action (its message). Rules match the exact path (case-insensitive, one optional trailing slash), never a prefix. Targets are built from constants and
/// validated tokens only, so no visitor-supplied host or path is ever used (no open redirect), and no target is itself a source (no loop).
/// </summary>
public static class LegacyRedirects
{
    private const int Moved = 301;
    private const int Found = 302;
    private const int Permanent308 = 308;

    private static readonly string[] Kinds = ["players", "alliances", "kingdoms"];

    /// <summary>The rows that are served today.</summary>
    public static IReadOnlyList<LegacyRule> Active { get; } =
    [
        new("/scout", Scout, "S3"),
        new("/players", (r, _) => Auto(r, "/players", Typed("players", r.Without("type")), "/intel"), "S3"),
        new("/alliances", (r, _) => Auto(r, "/alliances", Typed("alliances", r.Without("type")), "/intel"), "S3"),
        new("/players/lookup", PlayerLookup, "S3"),
        new("/alliances/lookup", AllianceLookup, "S3"),
        new("/kingdoms/go", KingdomGo, "S3"),
        new("/kvk/go", KvkGo, "S3"),
        new("/plans", Plans, "S3"),
        new("/search", (r, _) => Auto(r, "/search", r.Query.ToList(), "/intel"), "S3"),
        new("/players/search", (r, _) => Auto(r, "/players/search", Typed("players", r.Without("type")), "/intel"), "S3"),
        new("/alliances/search", (r, _) => Auto(r, "/alliances/search", Typed("alliances", r.Without("type")), "/intel"), "S3"),
        new("/search/suggest", (r, _) => Fixed(r, "/search/suggest", r.Query.ToList(), "/intel/suggest", Permanent308), "S3"),
        new("/players/suggest", (r, _) => Fixed(r, "/players/suggest", Typed("players", r.Without("type")), "/intel/suggest", Permanent308), "S3"),
        new("/alliances/suggest", (r, _) => Fixed(r, "/alliances/suggest", Typed("alliances", r.Without("type")), "/intel/suggest", Permanent308), "S3"),
    ];

    /// <summary>
    /// The rows whose target does not exist yet. Not served. The sibling PR that creates the target moves the row to
    /// <see cref="Active"/> in the same PR (S7-a events, S4-h watchlist, S4-e quiet, S3-c suggest).
    /// </summary>
    public static IReadOnlyList<LegacyRule> Pending { get; } =
    [
        new("/events", (r, _) => Auto(r, "/events", [], "/schedule"), "S7", "/schedule"),
        new("/events/{kid}", EventsOfKingdom, "S7", "/schedule"),
        new("/events/go", EventsGo, "S7", "/schedule"),
        new("/watchlist", (r, _) => Auto(r, "/watchlist", r.Query.ToList(), "/intel/targets"), "S4", "/intel/targets"),
        new("/history/quiet", Quiet, "S4"),
    ];

    /// <summary>The first segment of every legacy path (active or pending): a request outside this set is never looked at further.</summary>
    public static readonly IReadOnlySet<string> FirstSegments = new HashSet<string>(StringComparer.Ordinal)
    {
        "scout", "players", "alliances", "search", "kingdoms", "kvk", "events", "watchlist", "history", "plans",
    };

    /// <summary>The exact-path form a rule matches on: lower case, one optional trailing slash removed, never empty.</summary>
    public static string Normalise(string? path)
    {
        var text = string.IsNullOrEmpty(path) ? "/" : path.ToLowerInvariant();
        if (text.Length > 1 && text[^1] == '/')
            text = text[..^1];
        return text;
    }

    /// <summary>The redirect for a GET or HEAD of <paramref name="path"/> with <paramref name="query"/>, or null when no active row applies.</summary>
    public static LegacyRedirect? Match(string path, IReadOnlyList<KeyValuePair<string, string>> query, LegacyOptions options) =>
        Run(Active, path, query, options);

    /// <summary>The redirect a pending row would give (tests only: pending rows are not served).</summary>
    public static LegacyRedirect? MatchPending(string path, IReadOnlyList<KeyValuePair<string, string>> query, LegacyOptions options) =>
        Run(Pending, path, query, options);

    private static LegacyRedirect? Run(IReadOnlyList<LegacyRule> rules, string path, IReadOnlyList<KeyValuePair<string, string>> query, LegacyOptions options)
    {
        var request = new LegacyRequest(Normalise(path), query);
        foreach (var rule in rules)
            if (rule.Apply(request, options) is { } hit)
                return hit;
        return null;
    }

    // ---- helpers ----

    private static LegacyRedirect? Auto(LegacyRequest r, string source, List<KeyValuePair<string, string>> query, string target) =>
        r.Path == source ? Fixed(r, source, query, target, null) : null;

    /// <summary>A fixed-target row: "auto" status (301, or 302 in temporary mode) unless <paramref name="status"/> pins it.</summary>
    private static LegacyRedirect? Fixed(LegacyRequest r, string source, List<KeyValuePair<string, string>> query, string target, int? status) =>
        r.Path == source ? new LegacyRedirect(Url(target, query), status ?? -1, source) : null;

    private static List<KeyValuePair<string, string>> Typed(string type, List<KeyValuePair<string, string>> rest)
    {
        rest.Insert(0, new("type", type));
        return rest;
    }

    private static string Url(string path, IEnumerable<KeyValuePair<string, string>> query)
    {
        var pairs = query.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)).ToList();
        return pairs.Count == 0 ? path : path + "?" + string.Join('&', pairs);
    }

    private static string K(int kid) => kid.ToString(CultureInfo.InvariantCulture);

    private static LegacyRedirect To(string pattern, string location, int status = Found) => new(location, status, pattern);

    /// <summary>Resolves an "auto" status (-1) with the redirect mode.</summary>
    public static int StatusOf(LegacyRedirect hit, LegacyOptions options) => hit.Status == -1 ? (options.Temporary ? Found : Moved) : hit.Status;

    // ---- rows ----

    private static LegacyRedirect? Scout(LegacyRequest r, LegacyOptions o)
    {
        if (r.Path != "/scout")
            return null;
        var type = Kinds.FirstOrDefault(k => string.Equals(k, r.Get("type")?.Trim(), StringComparison.OrdinalIgnoreCase));
        var compare = r.Get("compare") == "1";
        var rest = r.Without("type", "compare");
        if (type is not null)
            rest.Insert(0, new("type", type));
        return new LegacyRedirect(Url(compare ? "/intel/compare" : "/intel", rest), -1, "/scout");
    }

    private static LegacyRedirect? PlayerLookup(LegacyRequest r, LegacyOptions o)
    {
        if (r.Path != "/players/lookup")
            return null;
        var rest = r.Without("id");
        if (IdParsing.TryParseGovernorId(r.Get("id"), out var id))
            return To("/players/lookup", Url("/players/" + id, rest));
        // A name is a search: the Intel page runs it (and the exact governor-id form is tried there too).
        var text = r.Get("id")?.Trim();
        if (string.IsNullOrEmpty(text)) // nothing typed: the idle search page for players
            return To("/players/lookup", Url("/intel", Typed("players", rest)));
        var query = r.Without("id");
        query.Insert(0, new("q", text));
        query.Insert(0, new("type", "players"));
        return To("/players/lookup", Url("/intel", query));
    }

    private static LegacyRedirect? AllianceLookup(LegacyRequest r, LegacyOptions o)
    {
        if (r.Path != "/alliances/lookup")
            return null;
        var rest = r.Without("kid", "tag");
        if (IdParsing.TryParseKingdomId(r.Get("kid"), out var kid) && IdParsing.TryParseAllianceTag(r.Get("tag"), out var tag))
            return To("/alliances/lookup", Url($"/alliances/{K(kid)}/{Uri.EscapeDataString(tag)}", rest));
        // Not a valid pair: the search page tries "kingdom tag" (and finds the alliance by name or tag).
        var text = (r.Get("kid") + " " + r.Get("tag")).Trim();
        if (text.Length == 0) // nothing typed: the idle search page for alliances
            return To("/alliances/lookup", Url("/intel", Typed("alliances", rest)));
        rest.Insert(0, new("q", text));
        rest.Insert(0, new("type", "alliances"));
        return To("/alliances/lookup", Url("/intel", rest));
    }

    private static LegacyRedirect? KingdomGo(LegacyRequest r, LegacyOptions o)
    {
        if (r.Path != "/kingdoms/go")
            return null;
        var rest = r.Without("kid");
        if (IdParsing.TryParseKingdomId(r.Get("kid"), out var kid))
            return To("/kingdoms/go", Url("/kingdoms/" + K(kid), rest));
        var text = r.Get("kid")?.Trim();
        if (string.IsNullOrEmpty(text)) // nothing typed: the idle search page for kingdoms
            return To("/kingdoms/go", Url("/intel", Typed("kingdoms", rest)));
        rest.Insert(0, new("q", text));
        rest.Insert(0, new("type", "kingdoms"));
        return To("/kingdoms/go", Url("/intel", rest));
    }

    private static LegacyRedirect? KvkGo(LegacyRequest r, LegacyOptions o)
    {
        if (r.Path != "/kvk/go")
            return null;
        var rest = r.Without("kid");
        if (IdParsing.TryParseKingdomId(r.Get("kid"), out var kid))
            return To("/kvk/go", Url("/kvk/" + K(kid), rest));
        return null; // invalid input stays on the old action, which renders the "no such kingdom" message
    }

    private static LegacyRedirect? Plans(LegacyRequest r, LegacyOptions o) =>
        r.Path == "/plans" && !o.PlansPageEnabled ? To("/plans", Url("/account", r.Query), Found) : null;

    private static LegacyRedirect? EventsOfKingdom(LegacyRequest r, LegacyOptions o)
    {
        const string prefix = "/events/";
        if (!r.Path.StartsWith(prefix, StringComparison.Ordinal) || r.Path.Length == prefix.Length)
            return null;
        var segment = r.Path[prefix.Length..];
        if (!segment.All(char.IsAsciiDigit) || !int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out var kid) || !IdParsing.IsValidKingdomId(kid))
            return null;
        var rest = r.Query.ToList();
        rest.Insert(0, new("kingdom", K(kid)));
        return new LegacyRedirect(Url("/schedule", rest), -1, "/events/{kid}");
    }

    private static LegacyRedirect? EventsGo(LegacyRequest r, LegacyOptions o)
    {
        if (r.Path != "/events/go")
            return null;
        var rest = r.Without("kid");
        if (IdParsing.TryParseKingdomId(r.Get("kid"), out var kid))
            rest.Insert(0, new("kingdom", K(kid)));
        return To("/events/go", Url("/schedule", rest));
    }

    private static LegacyRedirect? Quiet(LegacyRequest r, LegacyOptions o)
    {
        if (r.Path != "/history/quiet")
            return null;
        var rest = r.Without("a");
        var parts = (r.Get("a") ?? "").Split('/', 2);
        if (parts.Length == 2 && IdParsing.TryParseKingdomId(parts[0], out var kid) && IdParsing.TryParseAllianceTag(parts[1], out var tag))
        {
            rest.Insert(0, new("tab", "quiet"));
            return To("/history/quiet", Url($"/alliances/{K(kid)}/{Uri.EscapeDataString(tag)}", rest));
        }

        // Without a valid "a" S4-e sends the visitor to their home alliance (it needs the visitor, so it is not a pure rule).
        rest.Insert(0, new("type", "alliances"));
        return To("/history/quiet", Url("/intel", rest));
    }
}
