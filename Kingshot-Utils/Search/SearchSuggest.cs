namespace Kingshot_Utils.Search;

/// <summary>A link offered before the matches, e.g. "Open player 183828662" when the text is a governor id.</summary>
public sealed record SuggestShortcut(string Href, string LabelKey, string Value);

/// <summary>
/// What a search field shows while the visitor types: a shortcut, the best stored matches, and a link to every
/// result. Built from the stored search index only, so typing never spends API calls.
/// </summary>
public sealed record SearchSuggestVm(
    string Kind,
    string Query,
    SuggestShortcut? Shortcut,
    IReadOnlyList<PlayerHit> Players,
    IReadOnlyList<AllianceHit> Alliances,
    bool TooShort,
    int MinChars,
    string MoreUrl
)
{
    public int Count => Players.Count + Alliances.Count;

    /// <summary>The visitor's text, trimmed and capped like the full search pages do.</summary>
    public static string Clean(string? q)
    {
        var text = (q ?? "").Trim();
        return text.Length > 100 ? text[..100] : text;
    }
}
