using System.Globalization;

namespace Kingshot_Utils.Features.Search;

/// <summary>A one-tap filter set on the empty Intel page (My alliance, My kingdom). A chip with no data is not drawn.</summary>
public sealed record QuickChip(string LabelKey, string Href);

/// <summary>Where the recents of this visitor live: the database (signed in), the browser (signed out) or nowhere (<c>search.recents_max</c> is 0).</summary>
public enum RecentsMode
{
    Off,
    Server,
    Local,
}

/// <summary>What the Intel page draws. <see cref="Result"/> is null while there is nothing to search yet (an empty query and no filters).</summary>
public sealed record IntelVm(
    string Query,
    SearchType Type,
    SearchFilters Filters,
    string PowerMinText,
    string PowerMaxText,
    SearchResult? Result,
    IReadOnlyList<RecentSearch> Recents,
    RecentsMode RecentsMode,
    IReadOnlyList<QuickChip> Chips,
    bool FiltersEnabled,
    int TcCeiling,
    bool Picking,
    int RecentsMax
)
{
    public static string TypeName(SearchType t) => t.ToString().ToLowerInvariant();

    public static SearchType TypeOf(string? text) =>
        text?.Trim().ToLowerInvariant() switch
        {
            "players" => SearchType.Players,
            "alliances" => SearchType.Alliances,
            "kingdoms" => SearchType.Kingdoms,
            _ => SearchType.All,
        };

    /// <summary>The page address for this search with some parts changed; <paramref name="drop"/> names filter parameters to leave out.</summary>
    public string Href(SearchType? type = null, int? page = null, params string[] drop)
    {
        var t = type ?? Type;
        var parts = new List<string>();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value) && !drop.Contains(key, StringComparer.Ordinal))
                parts.Add(key + "=" + Uri.EscapeDataString(value));
        }

        Add("type", t == SearchType.All ? null : TypeName(t));
        Add("q", Query);
        Add("kid", Filters.Kid?.ToString(CultureInfo.InvariantCulture));
        Add("tag", Filters.AllianceTag);
        Add("pmin", Filters.PowerMin?.ToString(CultureInfo.InvariantCulture));
        Add("pmax", Filters.PowerMax?.ToString(CultureInfo.InvariantCulture));
        Add("tmin", Filters.TcMin?.ToString(CultureInfo.InvariantCulture));
        Add("tmax", Filters.TcMax?.ToString(CultureInfo.InvariantCulture));
        if (page is > 1)
            parts.Add("page=" + page.Value.ToString(CultureInfo.InvariantCulture));
        return parts.Count == 0 ? "/intel" : "/intel?" + string.Join('&', parts);
    }
}

/// <summary>The recents drawn as a list on the Intel page. <paramref name="Server"/>: each row's remove button is a form post (signed in); otherwise a button the script handles (browser list).</summary>
public sealed record RecentsListVm(IReadOnlyList<RecentSearch> Rows, bool Server);
