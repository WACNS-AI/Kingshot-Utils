using Kingshot_Utils.Features.Events;

namespace Kingshot_Utils.Features.Schedule;

public enum ScheduleView
{
    Now,
    Today,
    Week,
}

public enum SignupButtonKind
{
    None,
    Open,
    Joined,
    Waitlist,
    JoinWaitlist,
    Full,
    Closed,
}

/// <summary>The sign-up button of one row: which state, the resource key of its text, and where it goes (the event's sign-up page).</summary>
public sealed record SignupButtonVm(SignupButtonKind Kind, string LabelKey, int? Position, string? Href)
{
    public static SignupButtonVm NoButton { get; } = new(SignupButtonKind.None, "", null, null);

    public bool Disabled => Kind is SignupButtonKind.Full or SignupButtonKind.Closed;

    public bool Visible => Kind != SignupButtonKind.None;
}

/// <summary>One line of the page. <see cref="ClosesUtc"/> is the sign-up deadline, only while the button still offers a place or a waiting spot.</summary>
public sealed record ScheduleRowVm(ScheduleItem Item, SignupButtonVm Button, int InCount, int WaitCount, int? Cap, DateTime? ClosesUtc, bool Mine);

public sealed record ScheduleDayVm(DateOnly Day, DateTime DayStartUtc, bool IsToday, IReadOnlyList<ScheduleRowVm> Rows);

/// <summary>The span the page asks the schedule for, plus the game-day edges the Today view and the header strip use.</summary>
public sealed record SchedulePeriod(DateTime FromUtc, DateTime ToUtc, DateTime LastResetUtc, DateTime NextResetUtc);

public sealed record ScheduleChipVm(string Token, bool Active, string Href);

public sealed record SchedulePageVm(
    ScheduleView View,
    int? Kid,
    bool IsHomeKingdom,
    string ZoneId,
    bool ZoneFellBack,
    DateTime NowUtc,
    SchedulePeriod Period,
    IReadOnlyList<ScheduleRowVm> Live,
    IReadOnlyList<ScheduleRowVm> Next,
    IReadOnlyList<ScheduleRowVm> Closing,
    IReadOnlyList<ScheduleRowVm> Today,
    IReadOnlyList<ScheduleDayVm> Days,
    IReadOnlyList<ScheduleRowVm> Earlier,
    IReadOnlyList<ScheduleChipVm> Chips,
    DateTimeOffset? ApiDataTime,
    bool ApiMissing,
    bool ApiStale,
    bool PartialError,
    bool Truncated,
    int Limit,
    bool CanFetch,
    int? UnmappedCount,
    bool ShowUtc,
    int RefreshSeconds,
    bool SignedIn
)
{
    public int RowCount => Live.Count + Next.Count + Closing.Count + Today.Count + Earlier.Count + Days.Sum(d => d.Rows.Count);
}

/// <summary>What pressing "Load it now" did.</summary>
public enum ScheduleFetchOutcome
{
    Loaded,
    Disabled,
    InvalidKingdom,
    TooFresh,
    CapReached,
    Unreachable,
}
