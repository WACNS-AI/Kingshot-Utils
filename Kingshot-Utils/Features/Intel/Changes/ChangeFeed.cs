using System.Globalization;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Changes;

/// <summary>
/// One change as pages and alerts see it. For <see cref="ChangeKinds.AllianceRenamed"/>, <c>Delta</c> is null when the tag changed and
/// <see cref="ChangeKinds.NameOnly"/> when only the name did. Rank changes carry the ranks as digits in <c>From</c> / <c>To</c>; transfers carry kingdom numbers.
/// </summary>
public sealed record ChangeEventVm(
    long Id,
    string EntityKind,
    long EntityId,
    long SubjectUid,
    string Kind,
    DateOnly Day,
    string? From,
    string? To,
    long? Delta,
    decimal? Pct,
    int Severity,
    int? Kid
);

/// <summary>Narrows an alliance feed to some kinds and/or one member.</summary>
public sealed record ChangeFilter(IReadOnlyCollection<string>? Kinds = null, long? SubjectUid = null)
{
    public static ChangeFilter None { get; } = new();
}

/// <summary>Raised by <see cref="ChangeDetectionJob"/> once per new change event, after it is stored. Failures of a handler never block detection.</summary>
public sealed record ChangeEventRecorded(long Id, string EntityKind, long EntityId, long SubjectUid, string Kind, int Severity, DateTime OccurredUtc) : IDomainEvent;

public interface IChangeFeed
{
    Task<IReadOnlyList<ChangeEventVm>> ForPlayerAsync(long uid, long? beforeId, int take, CancellationToken ct);

    Task<IReadOnlyList<ChangeEventVm>> ForAllianceAsync(long aid, long? beforeId, int take, ChangeFilter filter, CancellationToken ct);

    /// <summary>The events that mark days on a chart line.</summary>
    Task<IReadOnlyList<ChangeEventVm>> MarkersAsync(string entityKind, long entityId, DateOnly from, CancellationToken ct);

    /// <summary>One event; null when it was deleted or is about an opted-out player.</summary>
    Task<ChangeEventVm?> ByIdAsync(long id, CancellationToken ct);

    /// <summary>Several events by id in one read, keyed by id; ids that were deleted or are about an opted-out player are missing from the result.</summary>
    Task<IReadOnlyDictionary<long, ChangeEventVm>> ByIdsAsync(IEnumerable<long> ids, CancellationToken ct);
}

/// <summary>
/// Reads stored events (no MightPulse call). Events about opted-out players are dropped, <c>moved_city</c> is dropped unless <c>player.location</c> is allowed
/// for the visitor, and a severity-2 power event shows as a plain notable one unless <c>insights.anomalies</c> is allowed. Never carries shield, burn or location.
/// </summary>
[ListsPlayers(PrivacySurface.Feed)]
public sealed class ChangeFeed(ChangeStore store, IPlayerPrivacy privacy, IAccessService access, ISettings settings, TimeProvider time) : IChangeFeed
{
    public async Task<IReadOnlyList<ChangeEventVm>> ForPlayerAsync(long uid, long? beforeId, int take, CancellationToken ct)
    {
        if (take <= 0 || await Hidden(uid, ct))
            return [];
        // Rows dropped for the visitor (moved_city without player.location, opted-out subjects) must not shrink a page below what the caller
        // asked for, or a "take + 1" caller would think the feed has ended: read on until it is full or the events run out.
        var result = new List<ChangeEventVm>();
        var cursor = beforeId;
        var want = Math.Clamp(take, 1, 200);
        for (var round = 0; round < 5 && result.Count < want; round++)
        {
            var rows = await store.ForPlayerAsync(uid, cursor, want, ct);
            result.AddRange((await ShapeAsync(rows, ct)).Take(want - result.Count));
            if (rows.Count < want)
                break;
            cursor = rows[^1].Id;
        }

        return result;
    }

    public async Task<IReadOnlyList<ChangeEventVm>> ForAllianceAsync(long aid, long? beforeId, int take, ChangeFilter filter, CancellationToken ct)
    {
        if (take <= 0)
            return [];
        var from = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(-settings.Current(ChangeSettings.AllianceWindowDays));
        // Rows dropped for privacy must not shrink a page below what the caller asked for: read on until it is full or the events run out.
        var result = new List<ChangeEventVm>();
        var cursor = beforeId;
        var want = Math.Clamp(take, 1, 200);
        for (var round = 0; round < 5 && result.Count < want; round++)
        {
            var rows = await store.ForAllianceAsync(aid, cursor, want, filter, from, ct);
            result.AddRange((await ShapeAsync(rows, ct)).Take(want - result.Count));
            if (rows.Count < want)
                break;
            cursor = rows[^1].Id;
        }

        return result;
    }

    public async Task<IReadOnlyList<ChangeEventVm>> MarkersAsync(string entityKind, long entityId, DateOnly from, CancellationToken ct)
    {
        if (entityKind is not (ChangeKinds.Player or ChangeKinds.Alliance) || (entityKind == ChangeKinds.Player && await Hidden(entityId, ct)))
            return [];
        return await ShapeAsync(await store.MarkersAsync(entityKind, entityId, from, ct), ct);
    }

    public async Task<ChangeEventVm?> ByIdAsync(long id, CancellationToken ct)
    {
        var row = await store.ByIdAsync(id, ct);
        return row is null ? null : (await ShapeAsync([row], ct)).FirstOrDefault();
    }

    public async Task<IReadOnlyDictionary<long, ChangeEventVm>> ByIdsAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var distinct = ids.Distinct().ToList();
        if (distinct.Count == 0)
            return new Dictionary<long, ChangeEventVm>();
        return (await ShapeAsync(await store.ByIdsAsync(distinct, ct), ct)).ToDictionary(v => v.Id);
    }

    private async Task<bool> Hidden(long uid, CancellationToken ct) =>
        uid > 0 && await privacy.IsOptedOutAsync(new PlayerRef(null, uid.ToString(CultureInfo.InvariantCulture)), ct);

    private async Task<IReadOnlyList<ChangeEventVm>> ShapeAsync(IReadOnlyList<ChangeEventRow> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
            return [];
        var location = rows.Any(r => r.Kind == ChangeKinds.MovedCity) && await access.CanAsync("player.location", ct);
        var anomalies = rows.Any(r => r.Severity >= ChangeKinds.Anomaly) && await access.CanAsync("insights.anomalies", ct);
        var hidden = new Dictionary<long, bool>();
        var list = new List<ChangeEventVm>(rows.Count);
        foreach (var r in rows)
        {
            if (r.Kind == ChangeKinds.MovedCity && !location)
                continue;
            if (await IsHiddenAsync(r.EntityKind == ChangeKinds.Player ? r.EntityId : 0, hidden, ct) || await IsHiddenAsync(r.SubjectUid, hidden, ct))
                continue;
            var severity = r.Severity >= ChangeKinds.Anomaly && !anomalies ? ChangeKinds.Notable : r.Severity;
            list.Add(new(r.Id, r.EntityKind, r.EntityId, r.SubjectUid, r.Kind, DateOnly.FromDateTime(r.Day), r.ValueFrom, r.ValueTo, r.Delta, r.Pct, severity, r.Kid));
        }

        return list;
    }

    private async Task<bool> IsHiddenAsync(long uid, Dictionary<long, bool> memo, CancellationToken ct)
    {
        if (uid <= 0)
            return false;
        if (!memo.TryGetValue(uid, out var hidden))
            memo[uid] = hidden = await Hidden(uid, ct);
        return hidden;
    }
}
