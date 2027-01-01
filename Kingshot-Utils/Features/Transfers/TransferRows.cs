using System.Globalization;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>A transfer group: the kingdoms players could move between, and when its moves were last read.</summary>
public sealed record TransferGroupRow(int Group, int FirstKid, int LastKid, DateTime? ReadUtc);

/// <summary>One recorded transfer, keyed by its month (<c>2026-11</c>).</summary>
public sealed record TransferWindow(string Month, string? Name, DateTime? StartsUtc, DateTime? EndsUtc, bool Live, IReadOnlyList<TransferGroupRow> Groups);

/// <summary>One player who moved. <see cref="SeenUtc"/> is when the move was noticed.</summary>
public sealed record TransferMove(long Uid, long GovernorId, string? Name, string? Tag, long? Power, int? TownCenter, int FromKid, int ToKid, DateTime? SeenUtc);

/// <summary>From the API's answer to the rows the store keeps.</summary>
public static class TransferRows
{
    /// <summary>The first second past year 9999, which a <see cref="DateTime"/> cannot hold.</summary>
    private const double EndOfTime = 253_402_300_800d;

    /// <summary>
    /// The moves worth storing. A row without a uid or governor id cannot be matched to a removal, and one without two different kingdoms is
    /// no move: both are skipped. The last row of a player wins.
    /// </summary>
    public static IReadOnlyList<TransferMove> From(IEnumerable<TransferMoveDto>? rows)
    {
        var moves = new Dictionary<long, TransferMove>();
        foreach (var r in rows ?? [])
        {
            if (r is not { Uid: > 0, GovernorId: > 0, FromKingdom: > 0, ToKingdom: > 0 } || r.FromKingdom == r.ToKingdom)
                continue;
            var townCenter = r.TownCenterLevel is >= 0 and <= short.MaxValue ? r.TownCenterLevel : null;
            moves[r.Uid.Value] = new TransferMove(
                r.Uid.Value, r.GovernorId.Value, r.NickName, r.AllianceAbbr, r.Power, townCenter, r.FromKingdom.Value, r.ToKingdom.Value, Utc(r.SeenAt)
            );
        }

        return [.. moves.Values];
    }

    /// <summary>The player a move is about, as the privacy check asks for it.</summary>
    public static PlayerRef Ref(TransferMove m) =>
        new(m.GovernorId.ToString(CultureInfo.InvariantCulture), m.Uid.ToString(CultureInfo.InvariantCulture));

    /// <summary>The API's Unix seconds as UTC; null when there is no usable time.</summary>
    public static DateTime? Utc(double? unixSeconds) =>
        unixSeconds is > 0 and < EndOfTime ? DateTime.UnixEpoch.AddTicks((long)(unixSeconds.Value * TimeSpan.TicksPerSecond)) : null;
}
