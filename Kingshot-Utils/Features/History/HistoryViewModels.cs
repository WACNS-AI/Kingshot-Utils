using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.History;

/// <summary>A line for the server-drawn trend: points oldest first, nulls break the line.</summary>
public sealed record TrendVm(IReadOnlyList<Point> Points, string LabelKey);

/// <summary>A member named in a history list. <see cref="GovernorId"/> is null when it was never seen.</summary>
public sealed record MemberRef(long Uid, long? GovernorId, string? Name);

public sealed record MemberChangeVm(MemberRef Member, long Change);

public sealed record RosterEventVm(MemberRef Member, DateOnly Day, bool Joined);

public sealed record WindowRankingVm(int Days, IReadOnlyList<MemberChangeVm> Gainers, IReadOnlyList<MemberChangeVm> Stallers);

public sealed record PlayerHistoryVm(
    TrendVm Power,
    long? Change7d,
    long? Change30d,
    IReadOnlyList<NameChange> AllianceMoves,
    IReadOnlyList<NameChange> NameChanges,
    DateOnly From,
    DateOnly To
);

public sealed record AllianceHistoryVm(
    TrendVm Power,
    long? Change7d,
    long? Change30d,
    string? RenamedFrom,
    IReadOnlyList<RosterEventVm> RosterChanges,
    IReadOnlyList<WindowRankingVm> Rankings,
    IReadOnlyList<MemberRef> PossiblyInactive,
    int InactiveDays,
    DateOnly From,
    DateOnly To
);

public sealed record KingdomHistoryVm(TrendVm Power, long? Change7d, long? Change30d, DateOnly From, DateOnly To);

/// <summary>One member on the quiet-members list, with event reliability when the owner marked enough attendance.</summary>
public sealed record QuietMemberVm(MemberRef Member, long? Power, QuietResult Result, Kingshot_Utils.Features.Events.Reliability? Reliability);

/// <summary>An alliance the quiet list can show: the home alliance and watched ones.</summary>
public sealed record QuietAllianceOption(int Kid, string Tag);

/// <summary>One quiet-list group: its total, and its page of members when it was loaded (null = a closed fold that was not asked for).</summary>
public sealed record QuietGroupVm(QuietStatus Status, long Total, Paged<QuietMemberVm>? Page);

public sealed record QuietMembersVm(
    IReadOnlyList<QuietAllianceOption> Options,
    QuietAllianceOption? Selected,
    IReadOnlyList<QuietGroupVm> Groups, // always three: Quiet, RecentSignals, NotEnoughData
    int Days,
    bool HasRoster
)
{
    /// <summary>The newest roster day the list is built from; null without rosters.</summary>
    public DateOnly? LatestDay { get; init; }
}

/// <summary>A watched player or alliance: latest name and power, 7-day change and the day of its latest snapshot.</summary>
public sealed record WatchedChange(string? Name, long? Power, long? Change7d, DateOnly? LatestDay);
