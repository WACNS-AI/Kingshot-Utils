using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>The sort orders of the My targets list (spec S4 §4.7). <c>added</c> is the default: newest first.</summary>
public static class TargetSorts
{
    public const string Added = "added";
    public const string Power = "power";
    public const string Delta = "delta";
    public const string Name = "name";
    public const string LastChange = "lastchange";

    public static readonly IReadOnlyList<string> All = [Added, Power, Delta, Name, LastChange];

    public static string Normalise(string? sort) => All.Contains(sort ?? "", StringComparer.Ordinal) ? sort! : Added;

    /// <summary>Orders summaries; a missing number or name sorts last. Ties keep the order given (newest added first).</summary>
    public static IReadOnlyList<T> Order<T>(IEnumerable<T> items, string sort, Func<T, TargetSummary> summary) =>
        Normalise(sort) switch
        {
            Power => items.OrderBy(i => summary(i).Power is null).ThenByDescending(i => summary(i).Power).ToList(),
            Delta => items.OrderBy(i => summary(i).Delta7 is null).ThenByDescending(i => summary(i).Delta7).ToList(),
            Name => items.OrderBy(i => summary(i).Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
            LastChange => items.OrderBy(i => summary(i).LastChangeDay is null).ThenByDescending(i => summary(i).LastChangeDay).ToList(),
            _ => items.ToList(),
        };
}

/// <summary>What the list is asked for. <see cref="GroupId"/>: null all, 0 ungrouped, else one group.</summary>
public sealed record TargetsQuery(string Sort, TargetKind? Kind, long? GroupId, int Page);

/// <summary>One row of the list: the summary and what the page needs to draw its chips and links.</summary>
public sealed record TargetItem(
    TargetSummary Summary,
    long? GroupId,
    string Href,
    string RefreshKey,
    int? DeadDays,
    bool NeverRead,
    bool NotRefreshedDaily
);

public sealed record TargetsPageVm(
    Paged<TargetItem> Items,
    IReadOnlyList<TargetGroup> Groups,
    int Total,
    int Ungrouped,
    int Cap,
    int KindPlayers,
    int KindAlliances,
    int KindKingdoms,
    TargetsQuery Query,
    IReadOnlyList<string> SuggestedGroups,
    int NoteMaxChars,
    int NotePreviewChars,
    bool ShowFeatured,
    string? Notice,
    IReadOnlyList<TargetAlert>? Alerts = null
);
