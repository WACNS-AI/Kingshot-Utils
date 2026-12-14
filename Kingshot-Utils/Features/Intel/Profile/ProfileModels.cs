using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Charts;
using Kingshot_Utils.Features.Intel.Troops;

namespace Kingshot_Utils.Features.Intel.Profile;

/// <summary>A kingdom rank beside a stat ("#12 in K240"). <see cref="Href"/> opens the board when the slug is known.</summary>
public sealed record RankChipVm(int Rank, long? Kid, string? Href);

/// <summary>The chips of one stat tile (<see cref="Id"/> is its <c>data-stat</c>): the kingdom rank and the 7-day move (null when there is none to show). The view writes the label and the value.</summary>
public sealed record StatTileVm(string Id, RankChipVm? Rank, long? Delta7);

/// <summary>A "players like you" row. <see cref="RankGap"/> is negative above the player (a smaller rank number) and positive below.</summary>
public sealed record PeerVm(string? Name, string? Href, int RankGap, long Power);

/// <summary>A hero of the lineup card: portrait art, gear completion and the four gear icons with their enhancement level.</summary>
public sealed record LineupHeroVm(LineupEntry Entry, GameArtVm Art, GearCompletion Gear, IReadOnlyList<GearIconVm> GearIcons);

public sealed record GearIconVm(GameArtVm Art, int? Enhancement);

/// <summary>The badge row: shield or burn, office, language, then the troop chips. <see cref="Shown"/> are drawn, <see cref="Folded"/> sit behind the "+n" chip.</summary>
public sealed record BadgeVm(string Kind, string Text, string? Title = null, string? Href = null, string? Tone = null, TroopBadgeVm? Troop = null, string? AsOf = null);

public sealed record BadgeRowVm(IReadOnlyList<BadgeVm> Shown, IReadOnlyList<BadgeVm> Folded);

/// <summary>The feed section: the events (newest first), whether more exist (a "Show more" link with <see cref="NextBefore"/>) and a flag for the load failing (the page still renders).</summary>
public sealed record ChangeFeedVm(IReadOnlyList<ChangeEventVm> Events, long? NextBefore, bool Failed, int WindowDays);

/// <summary>Everything the profile adds on top of the live player read. Every part may be empty: each hides itself, none is a placeholder.</summary>
public sealed record ProfileExtrasVm
{
    public InsightStatus InsightStatus { get; init; } = InsightStatus.NoData;
    public IReadOnlyList<Verdict> Verdicts { get; init; } = [];
    public TrendLabel Trend { get; init; } = TrendLabel.Unknown;
    public IReadOnlyList<StatTileVm> Tiles { get; init; } = [];
    public IReadOnlyList<PeerVm> Peers { get; init; } = [];
    public IReadOnlyList<LineupHeroVm> Lineup { get; init; } = [];
    public int HeroCount { get; init; }

    /// <summary>True when the lineup has heroes but not one has a gear level: the page shows one "Gear not available" line instead of a column of "Not available".</summary>
    public bool GearAllUnknown { get; init; }

    public BadgeRowVm Badges { get; init; } = new([], []);
    public IntelChartVm? Chart { get; init; }
    public ChangeFeedVm? Changes { get; init; }

    /// <summary>The notice shown in place of the feed when <c>history.changes</c> is not open to this visitor (sign in, link, verify); null when the feed is allowed or the key is off.</summary>
    public Kingshot_Utils.Features.Access.FeatureGate? ChangesGate { get; init; }
    public AkaNames Aka { get; init; } = new([], 0);
}

/// <summary>What the page asks for in its query: the chart's metric and range, and the hero card to open.</summary>
public sealed record ProfileQuery(string? Metric, int? RangeDays, int? Hero)
{
    public static ProfileQuery Default { get; } = new(null, null, null);
}

/// <summary>One verdict line ready to draw: the finished sentence and its tone (<c>good</c>, <c>neutral</c>, <c>warn</c> or <c>bad</c>).</summary>
public sealed record VerdictLineVm(string Text, string Tone, string? VerdictKey = null);

/// <summary>Model of <c>K/_VerdictLines</c>: one to three lines, an optional trend chip beside them, and a note when the history is too short for more.</summary>
public sealed record VerdictLinesVm(IReadOnlyList<VerdictLineVm> Lines, string? TrendText, string? TrendTone, string? Note);

/// <summary>Model of <c>Intel/_ChangeFeed</c>: the feed and the "Show more" link (null when nothing older exists).</summary>
public sealed record ChangeFeedPartialVm(ChangeFeedVm Feed, string? MoreHref);

/// <summary>The rows of one day in a feed, under their heading ("Today", "Yesterday" or the date).</summary>
public sealed record FeedDayGroupVm(string Heading, DateOnly Day, IReadOnlyList<ChangeRowVm> Rows);
