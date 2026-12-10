using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Me;

namespace Kingshot_Utils.Features.Home;

/// <summary>Which Home the visitor gets (S9 section 4.1). One route, one mode per visit.</summary>
public enum HomeMode
{
    /// <summary>Signed in, a player linked: the personal page.</summary>
    Command,

    /// <summary>Signed in, no player linked yet: one field links it.</summary>
    FirstRun,

    /// <summary>A kingdom is known (the site's, a remembered one or the visitor's own) but this is not a personal page: signed out, or signed in without the dashboard.</summary>
    KingdomBriefing,

    /// <summary>Signed out and no kingdom known: hero, kingdom field, public gift codes, reset countdown, search (fix plan 2.10).</summary>
    Welcome,

    /// <summary>The owner, with no home kingdom and no linked player: the set-up notice first.</summary>
    NotConfigured,
}

public enum SectionState
{
    Ok,
    Empty,
    Stale,
    Hidden,
    Failed,
}

/// <summary>One section of the page with its own state, so a failing section shows one line and never takes the page down (S9 decision H2).</summary>
public sealed record Section<T>(SectionState State, T? Model, DateTimeOffset? DataTime = null)
{
    public static Section<T> Hidden { get; } = new(SectionState.Hidden, default);

    public static Section<T> Failed { get; } = new(SectionState.Failed, default);

    public static Section<T> Ok(T model, DateTimeOffset? dataTime = null) => new(SectionState.Ok, model, dataTime);
}

/// <summary>What the query string of <c>GET /</c> says (a fixed set of whitelisted flags; anything else is ignored).</summary>
public sealed record HomeRequest(
    string? LinkFlag = null,
    string? LinkQuery = null,
    bool JustLinked = false,
    bool CheckLater = false,
    string? LinkId = null
)
{
    public static HomeRequest Empty { get; } = new();
}

/// <summary>The inputs of the mode choice, so the matrix is one pure function.</summary>
/// <param name="SignedIn">Any signed-in visitor, the owner included.</param>
/// <param name="IsOwner">The owner.</param>
/// <param name="DashboardOpen">The <c>me.dashboard</c> gate is Allowed, or only asks for a player link.</param>
/// <param name="HasGovernor">An account with a linked player.</param>
/// <param name="KingdomKnown">The entry context found a kingdom (own, remembered or the site's).</param>
/// <param name="SignedOutEnabled">The <c>home.signed_out.enabled</c> switch.</param>
public sealed record HomeModeInputs(
    bool SignedIn,
    bool IsOwner,
    bool DashboardOpen,
    bool HasGovernor,
    bool KingdomKnown,
    bool SignedOutEnabled
);

public static class HomeModePicker
{
    public static HomeMode Pick(HomeModeInputs i)
    {
        if (i.SignedIn)
        {
            if (i.DashboardOpen)
            {
                if (i.HasGovernor)
                    return HomeMode.Command;
                // The owner of a site nobody has set up gets the set-up notice; every other signed-in visitor links a player first.
                return i.IsOwner && !i.KingdomKnown ? HomeMode.NotConfigured : HomeMode.FirstRun;
            }

            return i.KingdomKnown ? HomeMode.KingdomBriefing : HomeMode.Welcome;
        }

        return i.KingdomKnown && i.SignedOutEnabled ? HomeMode.KingdomBriefing : HomeMode.Welcome;
    }
}

/// <summary>The percentile ring: its fill (0 to 100), the big and small text and the accessible name's parts.</summary>
public sealed record MyRingVm(double Value, string Big, string Small, bool Top, int Number, int Kid);

/// <summary>My player (S9 section 4.3). Every number may be null: the card says "not available" and never invents one.</summary>
public sealed record MyPlayerVm(
    string GovernorId,
    string? Name,
    string? AvatarUrl,
    int? Kid,
    string? AllianceTag,
    int RoleRank,
    bool OptedOut,
    bool NotRead,
    bool Stale,
    DateTimeOffset? DataTime
)
{
    public long? Power { get; init; }
    public double? Power7dPct { get; init; }
    public IReadOnlyList<double> Spark { get; init; } = [];
    public int? AllianceRank { get; init; }
    public int? AllianceCount { get; init; }
    public double? Pct30 { get; init; }
    public RelLabel? Rel30 { get; init; }
    public MyRingVm? Ring { get; init; }
    public bool OutsideTop100 { get; init; }
    public IReadOnlyList<Verdict> Verdicts { get; init; } = [];

    /// <summary>History is too short for a trend: the card says so in one line (the days stored, so far).</summary>
    public bool Thin { get; init; }
    public int StoredDays { get; init; }

    /// <summary>The Advisor's next step, or null when the Advisor is hidden or switched off here.</summary>
    public AdvisorStepVm? Advisor { get; init; }
}

/// <summary><see cref="NextAction"/> is null when the user has no saved Advisor account (the card then invites them to start).</summary>
public sealed record AdvisorStepVm(string? NextAction, string? FollowUp);

/// <summary>One upcoming schedule item for the signed-out "Coming up" card.</summary>
public sealed record ComingUpVm(string Title, string? TitleKey, IReadOnlyList<string> TitleArgs, DateTime StartsUtc, bool Live);

/// <summary>"Kingdom {kid} today" and "Coming up" for a visitor whose page is not personal (S9 section 4.11).</summary>
public sealed record KingdomBriefingVm(int Kid, IReadOnlyList<Verdict> Verdicts, IReadOnlyList<ComingUpVm> ComingUp, bool ShowComingUp);

/// <summary>One stored name match for the first run's "Which one is you?".</summary>
public sealed record NameMatchVm(string GovernorId, string Name, string? Tag, string? Meta);

/// <summary>The first run (S9 section 4.10): the one field, and what the last submit said.</summary>
/// <param name="LinkId">The ID the last submit was about (shown in "could not find player {id}" and the claim link).</param>
public sealed record FirstRunVm(bool Enabled, string? Flag, string? Query, string? LinkId, IReadOnlyList<NameMatchVm> Matches);

/// <summary>
/// The Welcome first screen: the newest active gift codes (empty when the list is hidden or the setting is 0), how many are active,
/// the next daily reset and the next scheduled item (null when none or the calendar is hidden).
/// </summary>
public sealed record WelcomeVm(IReadOnlyList<string> Codes, long ActiveCount, DateTime NextResetUtc, ComingUpVm? Next);

/// <summary>
/// What the page needs besides the sections: whose kingdom it is (the entry context's answer), the first-screen facts, the Kingdom watch rows (S9-d
/// reduced the feed), the claim notice a redirect carried and the auto-reload the page asks for.
/// </summary>
public sealed record HomeFrameVm(bool Configured, int? Kid, string? Tag, Entry.EntrySource? Source, bool Personal)
{
    public static HomeFrameVm NotConfigured { get; } = new(false, null, null, null, false);

    /// <summary>The first screen's content when no kingdom is known (<see cref="Configured"/> is false); null otherwise.</summary>
    public WelcomeVm? Welcome { get; init; }

    /// <summary>The Kingdom watch rows, newest first; empty when the feed is off, failed or not read.</summary>
    public IReadOnlyList<FeedItemVm> Feed { get; init; } = [];

    /// <summary>What a press that started no claim run found, from the redirect's whitelisted flag; null otherwise.</summary>
    public ClaimAllResult? ClaimNotice { get; init; }

    /// <summary>Seconds between the gift card's checks on an active claim run (the owner's setting).</summary>
    public int ClaimPollSeconds { get; init; } = 5;

    /// <summary>Seconds for <c>&lt;meta name="retry-after"&gt;</c> while a KvK prep day is live for my kingdom (or its scores are being prepared); null otherwise.</summary>
    public int? RetryAfterSeconds { get; init; }
}

/// <summary>
/// The Home page (S9): the mode, the visitor and one state per section. Every section is independent, so one that fails shows one line and never takes the page down.
/// </summary>
public sealed record MyCommandVm(
    HomeMode Mode,
    MeContext Me,
    Access.FeatureGate DashboardGate,
    Section<MyPlayerVm> Player,
    Section<GiftCodes.GiftCardVm> Gift,
    Section<KingdomBriefingVm> Kingdom,
    FirstRunVm? FirstRun,
    bool JustLinked,
    bool CheckLater,
    bool MovedNotice,
    HomeFrameVm Frame,
    BriefingVm? Briefing = null
)
{
    /// <summary>KvK now (S9-c); Hidden outside the Command mode.</summary>
    public Section<KvkNowVm> KvkNow { get; init; } = Section<KvkNowVm>.Hidden;

    /// <summary>Alerts from my targets with the "since your last visit" divider (S9-d); hidden outside Command mode and when <c>intel.targets</c> is not open.</summary>
    public Section<HomeAlertsVm> Alerts { get; init; } = Section<HomeAlertsVm>.Hidden;
}

public interface IMyCommand
{
    Task<MyCommandVm> BuildAsync(HomeRequest request, CancellationToken ct);
}
