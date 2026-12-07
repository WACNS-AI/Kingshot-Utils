namespace Kingshot_Utils.Features.Search;

/// <summary>What the visitor is searching: everything, or one kind.</summary>
public enum SearchType
{
    All,
    Players,
    Alliances,
    Kingdoms,
}

/// <summary>Suggest: the spotlight's few rows per group. Page: the full page with paging.</summary>
public enum SearchMode
{
    Suggest,
    Page,
}

/// <summary>The filters of the Intel page (S3 §5.2); a null part is not applied.</summary>
public sealed record SearchFilters(int? Kid = null, string? AllianceTag = null, long? PowerMin = null, long? PowerMax = null, int? TcMin = null, int? TcMax = null)
{
    public static SearchFilters None { get; } = new();

    public bool IsEmpty => Kid is null && AllianceTag is null && PowerMin is null && PowerMax is null && TcMin is null && TcMax is null;

    /// <summary>How many filter fields are set (the "Filters 2" on the phone button).</summary>
    public int Count => new object?[] { Kid, AllianceTag, PowerMin, PowerMax, TcMin, TcMax }.Count(v => v is not null);

    /// <summary>A filter-only search needs a kingdom or an alliance tag so the scan stays on an index.</summary>
    public bool HasScope => Kid is not null || AllianceTag is not null;
}

public sealed record SearchRequest(string Query, SearchType Type, SearchFilters Filters, int Page, SearchMode Mode);

/// <summary>
/// One result row. <paramref name="Kind"/> is players, alliances, kingdoms or pages. <paramref name="Href"/> is empty for a row that links nowhere
/// (a removed player). <paramref name="Live"/> marks the "look up live" row. <paramref name="RefKey"/> is what <c>/intel/recent</c> stores (governor id, "kid/TAG" or kid; empty for a page).
/// </summary>
public sealed record SearchHit(string Kind, string Title, string? Tag, string? Meta, string Href, bool Live, string RefKey);

/// <summary><paramref name="Total"/> is how many rows match (capped at the reach cap); <paramref name="Notice"/> is a line under the group (the "no stored TC level" note).</summary>
public sealed record SearchGroup(string Kind, IReadOnlyList<SearchHit> Hits, long Total, string? Notice = null);

/// <summary>A type whose gate asks for a sign-in: the page says so, with a link, in place of the group.</summary>
public sealed record SignInPrompt(string Kind, string Href);

/// <summary>What the spotlight and the Intel page show for one query.</summary>
public sealed record SearchResult(
    string Query,
    bool TooShort,
    bool NeedScope,
    IReadOnlyList<SearchGroup> Groups,
    IReadOnlyList<SignInPrompt> SignIn,
    int HiddenNoTc
)
{
    public int MinChars { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 10;

    /// <summary>The search runs only on the stored index: set while <c>SearchRebuildJob</c> is rebuilding it (the "catching up" line).</summary>
    public bool CatchingUp { get; init; }

    /// <summary>The kinds the visitor may search at all (a gate Hidden or off removes the chip; a sign-in gate keeps it).</summary>
    public IReadOnlyList<string> OpenKinds { get; init; } = [];

    /// <summary>Total matches per kind for the chips, before paging.</summary>
    public IReadOnlyDictionary<string, long> Counts { get; init; } = new Dictionary<string, long>();

    public int Count => Groups.Sum(g => g.Hits.Count);

    public static SearchResult Short(string query, int min) => new(query, true, false, [], [], 0) { MinChars = min };
}

public interface IUnifiedSearch
{
    Task<SearchResult> RunAsync(SearchRequest request, CancellationToken ct);
}

/// <summary>The kinds of hit and group, as the markup and the recents table name them.</summary>
public static class SearchKinds
{
    public const string Players = "players";
    public const string Alliances = "alliances";
    public const string Kingdoms = "kingdoms";
    public const string Pages = "pages";

    /// <summary>The <c>kind</c> column of <c>user_recent_search</c>.</summary>
    public const string RecentPlayer = "player";
    public const string RecentAlliance = "alliance";
    public const string RecentKingdom = "kingdom";

    public static string RecentKindOf(string kind) =>
        kind switch
        {
            Players => RecentPlayer,
            Alliances => RecentAlliance,
            Kingdoms => RecentKingdom,
            _ => "",
        };
}
