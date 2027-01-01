using System.Globalization;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>
/// Reads one group or the list of transfers and saves it. Removed players are left out before saving. A group counts as read when its read
/// started. Callers choose the call log's source.
/// </summary>
[ListsPlayers(PrivacySurface.Feed)]
public sealed class TransferFeedReader(
    IMightPulseRefresher refresher,
    TransferStore store,
    IPlayerPrivacy privacy,
    TimeProvider time,
    ILogger<TransferFeedReader>? logger = null
)
{
    /// <summary>
    /// The error code of a group answer without its list of moves. An empty list, or a count of 0 without one, means nobody moved.
    /// </summary>
    public const string NoMovesCode = "no_moves_list";

    /// <summary>The error code of a list of transfers without its list. An empty list is a good answer.</summary>
    public const string NoTransfersCode = "no_transfers_list";

    /// <summary>Why a list of transfers cannot be saved, null when it can.</summary>
    internal static string? Reject(TransferIndexDto answer) => answer.Transfers is null ? NoTransfersCode : null;

    /// <summary>Why a group answer cannot be saved, null when it can.</summary>
    internal static string? Reject(TransferGroupDto answer) => answer.Transfers is null && answer.Count != 0 ? NoMovesCode : null;

    /// <summary>Months before <paramref name="keptFrom"/> (<c>2026-01</c>; null keeps all) are left out: a purged month never comes back.</summary>
    public async Task<MightPulseResult<object>> ReadIndexAsync(string? keptFrom, CancellationToken ct)
    {
        var started = time.GetUtcNow().UtcDateTime;
        var result = await refresher.RefreshAsync(new TransfersResource(), CallPriority.Background, null, ct).ConfigureAwait(false);
        if (result is not { Status: MightPulseStatus.Ok, Value: TransferIndexDto index })
            return result;
        if (Reject(index) is { } rejected)
            return Unusable(result, rejected);

        await store
            .SaveIndexAsync(
                [.. Windows(index).Where(w => keptFrom is null || string.CompareOrdinal(w.Month, keptFrom) >= 0)],
                started,
                ct
            )
            .ConfigureAwait(false);
        return result;
    }

    private static MightPulseResult<object> Unusable(MightPulseResult<object> result, string code) =>
        result with { Status = MightPulseStatus.Unavailable, Value = null, ErrorCode = code };

    public async Task<MightPulseResult<object>> ReadGroupAsync(string month, TransferGroupRow group, CancellationToken ct)
    {
        var started = time.GetUtcNow().UtcDateTime;
        var result = await refresher
            .RefreshAsync(new TransferGroupResource(month, group.Group), CallPriority.Background, null, ct)
            .ConfigureAwait(false);
        if (result is not { Status: MightPulseStatus.Ok, Value: TransferGroupDto answer })
            return result;
        if (Reject(answer) is { } rejected)
            return Unusable(result, rejected);

        var moves = await privacy
            .FilterAsync(TransferRows.From(answer.Transfers), m => TransferRows.Ref(m), PrivacySurface.Feed, ct)
            .ConfigureAwait(false);
        var changed = await store
            .SaveGroupAsync(month, group, moves, TransferRows.Utc(answer.UpdatedAt), started, ct)
            .ConfigureAwait(false);
        logger?.LogDebug(
            "Transfers {Month} group {Group}: {Moves} moves, {Changed} rows changed",
            month,
            group.Group,
            moves.Count,
            changed
        );
        return result;
    }

    /// <summary>An entry without a month, or a group without a number or a range, cannot be asked for: it is skipped.</summary>
    internal static IReadOnlyList<TransferWindow> Windows(TransferIndexDto index) =>
        [
            .. (index.Transfers ?? [])
                .Where(t => DateOnly.TryParseExact(t?.Month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                .Select(t => new TransferWindow(
                    t.Month!,
                    t.Name,
                    TransferRows.Utc(t.StartsAt),
                    TransferRows.Utc(t.EndsAt),
                    t.Live == true,
                    [
                        .. (t.Groups ?? [])
                            .Where(g =>
                                g is { Group: > 0 and <= TransferGroupResource.MaxGroup, FirstKingdom: > 0 }
                                && g.LastKingdom >= g.FirstKingdom
                            )
                            .Select(g => new TransferGroupRow(g.Group!.Value, g.FirstKingdom!.Value, g.LastKingdom!.Value, null)),
                    ]
                )),
        ];
}
