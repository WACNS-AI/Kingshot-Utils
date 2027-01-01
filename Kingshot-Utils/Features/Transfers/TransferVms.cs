using System.Globalization;
using Kingshot_Utils.Features.Feeds;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>One player who moved; <see cref="OtherKid"/> is where they came from (in) or went to (out).</summary>
public sealed record TransferMoveVm(string GovernorId, string? Name, string? Tag, long? Power, int? TownCenter, int OtherKid, DateTime? SeenUtc);

/// <summary>The one text a kingdom's transfer shows instead of, or besides, its lists.</summary>
public enum TransferText
{
    None,
    NobodyMoved,
    NotRecorded,
    Failed,
    NotLoaded,
}

/// <summary>
/// A kingdom's transfer in one month. <see cref="ReadUtc"/> is the last good read (null: never), <see cref="Final"/> that it will not
/// be read again, <see cref="Outcome"/> the result of its own last load and <see cref="Load"/> what this view's load did (null: it
/// asked for none).
/// </summary>
public sealed record KingdomTransfersVm(
    int Kid,
    TransferWindow Window,
    IReadOnlyList<TransferWindow> Months,
    IReadOnlyList<TransferMoveVm> In,
    IReadOnlyList<TransferMoveVm> Out,
    int NetPlayers,
    long NetPower,
    DateTime? ReadUtc,
    bool Final,
    string? Outcome,
    FeedLoad? Load,
    int SettleDays
)
{
    /// <summary>A read is running: the pending notice shows, above the stored copy when there is one.</summary>
    public bool Pending => Load?.State == FeedLoadState.Loading;

    /// <summary>There are moves to show: the numbers and the lists, and with them the note that they may still grow.</summary>
    public bool ShowsLists => ReadUtc is not null && In.Count + Out.Count > 0;

    /// <summary>The listed moves without a known power: <see cref="NetPower"/> leaves them out.</summary>
    public int UnknownPower => In.Count(m => m.Power is null) + Out.Count(m => m.Power is null);

    /// <summary>
    /// The page and the kingdom page's section both ask this. A stored copy wins over a later failure; without one, a running
    /// read says it all.
    /// </summary>
    public TransferText Text =>
        ReadUtc is not null ? (ShowsLists ? TransferText.None : TransferText.NobodyMoved)
        : Pending ? TransferText.None
        : Outcome == TransferLoadOutcome.NotFound ? TransferText.NotRecorded
        : Outcome == TransferLoadOutcome.Failed || Load?.State == FeedLoadState.Failed ? TransferText.Failed
        : TransferText.NotLoaded;
}

/// <summary>
/// The kingdoms of one month by net power, for one group or all of them. <see cref="GroupsRead"/> of the <see cref="GroupsShown"/>
/// groups have been read; the others' kingdoms are not ranked. <see cref="OldestReadUtc"/> and <see cref="Final"/> speak of the read
/// ones only.
/// </summary>
public sealed record TransferRankingVm(
    TransferWindow Window,
    IReadOnlyList<TransferWindow> Months,
    int? Group,
    IReadOnlyList<KingdomTransferTotals> Rows,
    DateTime? OldestReadUtc,
    int GroupsRead,
    int GroupsShown,
    bool Final,
    int SettleDays
);

/// <summary>The transfers page of one kingdom: one of the two lists, a page of it.</summary>
public sealed record KingdomTransfersPageVm(KingdomTransfersVm Transfers, bool Departed, Paged<TransferMoveVm> Rows, bool CanLookup);

/// <summary>The ranking page of one month, a page of its rows.</summary>
public sealed record TransferRankingPageVm(TransferRankingVm Ranking, Paged<KingdomTransferTotals> Rows);

/// <summary>The kingdom page's section: the strongest arrivals under the three numbers.</summary>
public sealed record KingdomTransfersSectionVm(KingdomTransfersVm Transfers, IReadOnlyList<TransferMoveVm> Top, bool CanLookup);

public static class TransferMonth
{
    /// <summary>"November 2026" in the page's language; the source's own name is English only.</summary>
    public static string Name(string month)
    {
        var culture = SiteCultures.TryParse(CultureInfo.CurrentUICulture.Name) ?? CultureInfo.CurrentCulture;
        return DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first)
            ? first.ToString("MMMM yyyy", culture)
            : month;
    }
}
