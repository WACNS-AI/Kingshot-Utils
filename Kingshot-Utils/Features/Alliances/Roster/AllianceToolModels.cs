using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Intel.Charts;
using Kingshot_Utils.Features.Intel.Changes;

namespace Kingshot_Utils.Features.Alliances.Roster;

/// <summary>What this visitor may use on the roster: troop tiers (<c>player.troops</c>) and the quiet flag (<c>history.quiet</c>).</summary>
public sealed record RosterAccess(bool TiersAllowed, bool QuietAllowed, bool VerdictsAllowed);

/// <summary>The growth tile of the pulse strip: the window's power change as a numeral, a sparkline and the kingdom comparison.</summary>
public sealed record PulseGrowth(long? Change, double? Pct, IReadOnlyList<Point> Spark, RelLabel? Rel);

/// <summary>The pulse strip (fix plan §3.6). <see cref="Members"/> says whether there is enough history; <see cref="MinDays"/> goes into the "appears after n days" line.</summary>
public sealed record AlliancePulse(PulseMembers Members, PulseGrowth Growth, int WindowDays, int MinDays);

/// <summary>The roster with its extras and the pulse strip, built from one set of stored reads.</summary>
public sealed record AllianceToolData(IReadOnlyList<AllianceMemberVm> Roster, AlliancePulse? Pulse, int? QuietCount);

/// <summary>One group of the Quiet tab (quiet, recent signals, not enough data) after the opt-out list was applied.</summary>
public sealed record QuietTabGroup(QuietStatus Status, IReadOnlyList<QuietMemberVm> Rows);

/// <summary>The Quiet tab. <see cref="Available"/> is false when the stored history could not be read for exactly this alliance.</summary>
public sealed record QuietTab(bool Available, bool HasRoster, DateOnly? LatestDay, int Days, IReadOnlyList<QuietTabGroup> Groups);

/// <summary>The Growth tab: the rankings of every window, the power pyramid and the town-centre divisions, from the live roster and stored history.</summary>
public sealed record GrowthTab(
    IReadOnlyList<WindowRankingVm> Rankings,
    AllianceSideVm Side,
    int TopN,
    long? TopNPower,
    bool HasHistory
)
{
    /// <summary>Members with no stored sign of life for <see cref="InactiveDays"/> days (the old history fold's list, open to <c>history.view</c>); opted-out members dropped.</summary>
    public IReadOnlyList<MemberRef> PossiblyInactive { get; init; } = [];

    public int InactiveDays { get; init; }
}

/// <summary>One event of the Changes tab, already worded.</summary>
public sealed record AllianceChangeRow(string Anchor, string Text, string Icon, string Tone, DateOnly Day);

/// <summary>A filter chip of the Changes tab: <c>all</c>, <c>members</c>, <c>ranks</c> or <c>power</c>.</summary>
public sealed record ChangeChip(string Key, string Label, string Href, bool Active);

public sealed record ChangesTab(IReadOnlyList<AllianceChangeRow> Rows, IReadOnlyList<ChangeChip> Chips, string? MoreHref, bool Failed, int WindowDays);

/// <summary>The History tab: the power or members chart, the previous tag when the alliance was renamed, and who joined or left on which stored roster day.</summary>
public sealed record HistoryTab(IntelChartVm Chart, string? RenamedFrom, IReadOnlyList<RosterEventVm> RosterChanges);

/// <summary>The Alliance page tabs (spec S4 §4.6). A tab is hidden when its feature key is.</summary>
public sealed record AllianceTabDef(string Key, string LabelKey, string? GateKey);

public static class AllianceTabs
{
    public const string Roster = "roster";
    public const string Changes = "changes";
    public const string Quiet = "quiet";
    public const string Growth = "growth";
    public const string History = "history";

    /// <summary>In display order. The roster has no gate (the page's own <c>alliance.lookup</c> covers it).</summary>
    public static IReadOnlyList<AllianceTabDef> All { get; } =
    [
        new(Roster, "Alliances.Tab.Roster", null),
        new(Changes, "Alliances.Tab.Changes", "history.changes"),
        new(Quiet, "Alliances.Tab.Quiet", HistoryFeatures.Quiet),
        new(Growth, "Alliances.Tab.Growth", HistoryFeatures.View),
        new(History, "Alliances.Tab.History", HistoryFeatures.View),
    ];

    /// <summary>The tab asked for, or the roster when the value is empty or unknown (<c>?open=history</c> of old links opens the History tab).</summary>
    public static string Parse(string? tab, string? legacyOpen = null)
    {
        var key = tab?.Trim().ToLowerInvariant();
        if (All.Any(t => t.Key == key))
            return key!;
        return string.Equals(legacyOpen, "history", StringComparison.Ordinal) ? History : Roster;
    }
}
