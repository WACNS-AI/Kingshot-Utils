using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>
/// Full details for up to 50 players in one API call, saved as one stored copy per player (the pages read
/// <c>player:governor:{id}</c>); the batch copy itself is dropped.
/// </summary>
public static class PlayerBatch
{
    public const int MaxIds = MightPulseHttpClient.MaxBatchIds;

    /// <returns>The call's result and the governor ids it returned.</returns>
    public static async Task<(MightPulseResult<object> Result, IReadOnlySet<string> Found)> RefreshAsync(
        IMightPulseRefresher refresher,
        StoredResourceStore store,
        IReadOnlyList<string> ids,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        if (ids.Count is < 1 or > MaxIds)
            throw new ArgumentOutOfRangeException(nameof(ids), $"1 to {MaxIds} ids per batch.");
        var batch = new PlayersBatchResource(ids);
        var result = await refresher.RefreshAsync(batch, CallPriority.Background, null, ct).ConfigureAwait(false);
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (result.Status != MightPulseStatus.Ok || result.Value is not PlayersBatchDto dto)
            return (result, found);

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
        return (result, found);
    }
}
