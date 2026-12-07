namespace Kingshot_Utils.Features.AdminSite;

public enum QueueSeverity
{
    Info = 0,
    Warn = 1,
    Bad = 2,
}

/// <summary>
/// One thing waiting on the owner. <c>Key</c> is stable (<c>claims.open</c>, <c>sources.gift.7</c>) and is what a snooze is stored under;
/// <c>TitleKey</c> is a resource key whose placeholders are filled from <c>Args</c>; <c>Count</c> is what "grows" means for a snooze.
/// </summary>
public sealed record NeedsYouItem(
    string Key,
    string Group,
    QueueSeverity Severity,
    string TitleKey,
    IReadOnlyList<string> Args,
    int Count,
    DateTime? OldestUtc,
    string Href,
    string ActionKey
);

/// <summary>A group that could not be checked in time (or threw): shown as one Info row so the rest of the queue still draws.</summary>
public sealed record NeedsYouFailure(string Group);

/// <summary>
/// What the card draws. <c>Items</c> are the visible ones (snoozed ones removed), sorted; <c>Snoozed</c> are the hidden ones, for the fold.
/// </summary>
public sealed record NeedsYouResult(
    IReadOnlyList<NeedsYouItem> Items,
    IReadOnlyList<NeedsYouItem> Snoozed,
    IReadOnlyList<NeedsYouFailure> Failed,
    DateTime CheckedUtc
)
{
    public static NeedsYouResult Empty(DateTime nowUtc) => new([], [], [], nowUtc);

    /// <summary>Items that need a decision: Bad or Warn (what the header badge counts).</summary>
    public int Attention => Items.Count(i => i.Severity >= QueueSeverity.Warn);

    /// <summary>The result as a given reader may see it: a manager does not get items that lead to owner-only pages.</summary>
    public NeedsYouResult For(bool isOwner) =>
        isOwner
            ? this
            : this with
            {
                Items = Items.Where(i => !Kingshot_Utils.Admin.AdminOwnerOnly.IsOwnerOnlyHref(i.Href)).ToList(),
                Snoozed = Snoozed.Where(i => !Kingshot_Utils.Admin.AdminOwnerOnly.IsOwnerOnlyHref(i.Href)).ToList(),
            };
}

/// <summary>
/// One group of queue items (claims, privacy, codes ...). A source only reports; it never switches anything off. Later pieces
/// (schedule mapping, quota, screenshot review, languages, notifications) plug in by registering another source.
/// </summary>
public interface INeedsYouSource
{
    string Group { get; }

    Task<IReadOnlyList<NeedsYouItem>> ListAsync(DateTime nowUtc, CancellationToken ct);
}

public interface INeedsYouService
{
    /// <summary>The visible items, the snoozed ones and the groups that failed. Cached for <c>admin.queue.cache_seconds</c>.</summary>
    Task<NeedsYouResult> GetAsync(CancellationToken ct = default);

    /// <summary>Hides the item until <paramref name="hours"/> pass or its count grows. Drops the cache. False when the item is not in the queue or the hours are not one of the offered choices.</summary>
    Task<bool> SnoozeAsync(string key, int hours, string? by, CancellationToken ct = default);

    /// <summary>Drops the cached result (a domain event changed something the queue shows).</summary>
    void Invalidate();
}

/// <summary>What the card partial draws: the result as the reader may see it, the snooze choices, and whether this reader may snooze (the owner only), and whether the health tiles are clear too (then an empty queue is the page's "nothing needs you" answer).</summary>
public sealed record NeedsYouCardVm(NeedsYouResult Result, IReadOnlyList<int> SnoozeHours, bool CanSnooze, bool TilesClear);
