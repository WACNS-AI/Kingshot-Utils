using Kingshot_Utils.Features.Feeds;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>One player who moved; <see cref="OtherKid"/> is where they came from (in) or went to (out).</summary>
public sealed record TransferMoveVm(string GovernorId, string? Name, string? Tag, long? Power, int? TownCenter, int OtherKid, DateTime? SeenUtc);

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
    FeedLoad? Load
);

/// <summary>The kingdoms of one month by net power, for one group or all of them.</summary>
public sealed record TransferRankingVm(
    TransferWindow Window,
    IReadOnlyList<TransferWindow> Months,
    int? Group,
    IReadOnlyList<KingdomTransferTotals> Rows,
    DateTime? OldestReadUtc,
    bool Final
);
