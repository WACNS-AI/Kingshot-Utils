using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>
/// Full details for up to 50 players, in one API call when the keys have room for it, saved as one stored copy per player (the
/// pages read <c>player:governor:{id}</c>); the batch copy itself is dropped.
/// </summary>
public static class PlayerBatch
{
    public const int MaxIds = MightPulseHttpClient.MaxBatchIds;

    /// <summary>
    /// A list costs one request per player, so no key may have room for all of them this minute. It then goes out in smaller parts
    /// (the cost is the same) until nothing more fits. A part that fails with an exception ends it: that part is paid for and not sent
    /// again, the ones after it are handed back.
    /// </summary>
    /// <returns>
    /// The last call's result, the governor ids returned, and the ids that were never asked for and are worth asking for again soon
    /// (none when the calls were refused for a lasting reason, such as no key, the daily reserve or cached-only mode).
    /// </returns>
    public static async Task<(MightPulseResult<object> Result, IReadOnlySet<string> Found, IReadOnlyList<string> NotSent)> RefreshAsync(
        IMightPulseRefresher refresher,
        StoredResourceStore store,
        IReadOnlyList<string> ids,
        DateTimeOffset now,
        CancellationToken ct,
        ILogger? logger = null
    )
    {
        if (ids.Count is < 1 or > MaxIds)
            throw new ArgumentOutOfRangeException(nameof(ids), $"1 to {MaxIds} ids per batch.");
        var found = new HashSet<string>(StringComparer.Ordinal);
        int at = 0, size = ids.Count;
        while (true)
        {
            var part = ids.Skip(at).Take(size).ToList();
            MightPulseResult<object> result;
            try
            {
                result = await OneAsync(refresher, store, part, found, now, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "A list of {Count} players failed", part.Count);
                return (new MightPulseResult<object>(MightPulseStatus.Unavailable), found, ids.Skip(at + part.Count).ToList());
            }

            var again = ResilientMightPulseClient.CanRetrySoon(result);
            if (again || result.Status == MightPulseStatus.QuotaExhausted)
            {
                if (result.ErrorCode != ResilientMightPulseClient.NoRoomCode || part.Count == 1)
                    return (result, found, again ? ids.Skip(at).ToList() : []);
                size = part.Count / 2;
                continue;
            }

            at += part.Count;
            if (at >= ids.Count)
                return (result, found, []);
        }
    }

    private static async Task<MightPulseResult<object>> OneAsync(
        IMightPulseRefresher refresher,
        StoredResourceStore store,
        IReadOnlyList<string> ids,
        HashSet<string> found,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        var batch = new PlayersBatchResource(ids);
        var result = await refresher.RefreshAsync(batch, CallPriority.Background, null, ct).ConfigureAwait(false);
        if (result.Status != MightPulseStatus.Ok || result.Value is not PlayersBatchDto dto)
            return result;

        foreach (var p in dto.Players ?? [])
        {
            if ((p.GovernorId ?? p.Player?.GovernorId) is not { } gid)
                continue;
            var id = gid.ToString(CultureInfo.InvariantCulture);
            if (!ids.Contains(id))
                continue;
            found.Add(id);
            await store
                .SaveAsync(
                    new StoredCopy(
                        new PlayerResource(id, PlayerIdType.GovernorId).Key,
                        JsonSerializer.Serialize(p, MightPulseJson.Options),
                        MightPulseStatus.Ok,
                        now,
                        Math.Max(0, p.AgeSeconds ?? (result.DataTime is { } at
                            ? (int)Math.Clamp((now - at).TotalSeconds, 0, int.MaxValue)
                            : result.AgeSeconds ?? 0)),
                        null,
                        null
                    ),
                    ct
                )
                .ConfigureAwait(false);
        }

        await store.DeleteAsync(batch.Key, ct).ConfigureAwait(false);
        return result;
    }
}
