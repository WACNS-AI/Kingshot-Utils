namespace Kingshot_Utils.Features.Schedule;

/// <summary>Where a schedule item comes from. The order of the members is not the sort order: that is the <c>schedule.kind_order</c> setting.</summary>
public enum ScheduleKind
{
    ApiEvent,
    OwnerEvent,
    BearHunt,
    KvkDay,
    DailyReset,
}

public enum ScheduleState
{
    Upcoming,
    Live,
    Ended,
    Cancelled,
}

/// <summary><see cref="Predicted"/> is used by the kingdom calendar predictions of a later quarter.</summary>
public enum ScheduleConfidence
{
    Confirmed,
    Predicted,
}

/// <summary>
/// One line of the merged schedule. <see cref="Key"/> is stable: <c>api:{kid}:{normalizedName}:{startUnix}</c>, <c>evt:{eventId}</c> (a start
/// a repeat rule has not created yet is <c>evt:t{typeId}:{startUnix}</c>), <c>hunt:{id}</c>, <c>kvk:{kid}:{season}:{day}</c>, <c>reset:{yyyyMMdd}</c>.
/// </summary>
public sealed record ScheduleItem(
    string Key,
    ScheduleKind Kind,
    IReadOnlyList<ScheduleKind> AlsoFrom,
    string Title,
    string? TitleKey,
    string? Category,
    DateTime StartsUtc,
    DateTime? EndsUtc,
    ScheduleState State,
    ScheduleConfidence Confidence,
    int? Kid,
    long? Aid,
    long? EventId,
    string? SignupCode,
    bool SignupOpen,
    long? HuntId,
    long? EventTypeId
)
{
    /// <summary>The numeral of a KvK day or other text argument of <see cref="TitleKey"/>; empty for items with a plain title.</summary>
    public IReadOnlyList<string> TitleArgs { get; init; } = [];

    /// <summary>The normalized API event name an owner event was made from or adopted for (the link that lets the two merge).</summary>
    public string? ApiNameKey { get; init; }

    /// <summary>Keys of the other items merged into this one (an API event folded into an owner event), so a reminder for either key still finds it.</summary>
    public IReadOnlyList<string> AlsoKeys { get; init; } = [];
}

/// <summary>
/// What to list. <see cref="Kinds"/> names the sources that are asked (null: all), so an items list of one kind is not merged with the others.
/// <see cref="Limit"/> null means the <c>schedule.max_items</c> setting. The window is clamped to <c>schedule.window_days_max</c>.
/// <see cref="Uncut"/>: the caller filters the items further and cuts to its own limit afterwards, so neither the sources nor the merge cut
/// (the schedule page's chips, "Mine" above all, would otherwise lose matches that sort after the limit).
/// </summary>
public sealed record ScheduleQuery(
    DateTime FromUtc,
    DateTime ToUtc,
    IReadOnlySet<ScheduleKind>? Kinds = null,
    int? Kid = null,
    long? Aid = null,
    string? GovernorId = null,
    int? Limit = null,
    bool IncludeEnded = false,
    bool Uncut = false
);

public sealed record ScheduleResult(
    IReadOnlyList<ScheduleItem> Items,
    bool Partial,
    IReadOnlyDictionary<ScheduleKind, DateTimeOffset?> SourceAges
);

public interface IScheduleService
{
    Task<ScheduleResult> GetAsync(ScheduleQuery q, CancellationToken ct);

    /// <summary>One item by its stable key, or null (gone, unknown, malformed).</summary>
    Task<ScheduleItem?> FindAsync(string itemKey, CancellationToken ct);

    /// <summary>The next item that has not started yet, optionally of one kind and kingdom.</summary>
    Task<ScheduleItem?> NextAsync(ScheduleKind? kind, int? kid, CancellationToken ct);

    /// <summary>The first item that is live now.</summary>
    Task<ScheduleItem?> LiveNowAsync(int? kid, CancellationToken ct);
}

/// <summary>What one source answered: its items, and the data time of the stored copy behind them (null when it has no copy). <c>Unavailable</c> marks a result the source could not get (the schedule is then <c>Partial</c>).</summary>
public sealed record ScheduleSourceResult(IReadOnlyList<ScheduleItem> Items, DateTimeOffset? DataTime = null, bool Unavailable = false);

/// <summary>One per kind. A source returns the items overlapping the query window, with <see cref="ScheduleItem.State"/> as it knows it (the service sets the rest).</summary>
public interface IScheduleSource
{
    ScheduleKind Kind { get; }

    Task<IReadOnlyList<ScheduleItem>> GetAsync(ScheduleQuery q, CancellationToken ct);

    /// <summary>Like <see cref="GetAsync"/>, and says how old the stored copy behind the items is. The service calls this one.</summary>
    async Task<ScheduleSourceResult> ReadAsync(ScheduleQuery q, CancellationToken ct) => new(await GetAsync(q, ct));
}
