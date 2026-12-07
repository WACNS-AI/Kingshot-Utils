using System.Text.Json;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features.Insights;

/// <summary>Whether a player asked not to be shown. The seam the loader reads; until S1's opt-out facade lands it reads the removal list.</summary>
public interface IInsightPrivacy
{
    Task<bool> IsHiddenAsync(long uid, long? governorId, CancellationToken ct);
}

/// <summary>The insight engine's opt-out question, answered by the one privacy facade (S1's <see cref="Privacy.IPlayerPrivacy"/>).</summary>
public sealed class RemovalListInsightPrivacy(Privacy.IPlayerPrivacy privacy) : IInsightPrivacy
{
    public async Task<bool> IsHiddenAsync(long uid, long? governorId, CancellationToken ct) => await Privacy.PlayerPrivacyExtensions.IsOptedOutAsync(privacy, governorId, uid, ct);
}

/// <summary>A kingdom's stored top board as the engine reads it.</summary>
public sealed record BoardRow(long Uid, long? GovernorId, int Rank, long Score);

/// <summary>
/// Reads stored snapshots and history for the engine, never the MightPulse API (the board comes from the stored copy). Every list and
/// aggregate it returns leaves out opted-out players.
/// </summary>
public sealed class InsightSeriesLoader(HistoryStore history, InsightStore store, IInsightPrivacy privacy, StoredResourceStore? stored = null)
{
    public Task<bool> IsHiddenAsync(long uid, long? governorId, CancellationToken ct) => privacy.IsHiddenAsync(uid, governorId, ct);

    /// <summary>The uid for a request: its uid, else the uid last seen with the governor ID.</summary>
    public async Task<long?> ResolveUidAsync(PlayerInsightRequest r, CancellationToken ct)
    {
        if (r.Uid is { } uid)
            return uid;
        return r.GovernorId is { } g ? await history.UidOfGovernorAsync(g, ct) : null;
    }

    public Task<IReadOnlyList<PlayerDay>> PlayerAsync(long uid, DateOnly from, CancellationToken ct) => history.PlayerAsync(uid, from, ct);

    public Task<IReadOnlyList<AllianceDay>> AllianceAsync(long aid, DateOnly from, CancellationToken ct) => history.AllianceAsync(aid, from, ct);

    public Task<long?> AidOfAsync(int kid, string tag, CancellationToken ct) => history.AidOfAsync(kid, tag, ct);

    public Task<IReadOnlyList<KingdomDay>> KingdomAsync(int kid, DateOnly from, CancellationToken ct) => history.KingdomAsync(kid, from, ct);

    /// <summary>The percentile sample of a kingdom: each player's newest row since <paramref name="from"/>, opted-out players left out.</summary>
    public async Task<IReadOnlyList<SamplePlayer>> KingdomSampleAsync(int kid, DateOnly from, CancellationToken ct) =>
        await VisibleAsync(await store.KingdomSampleAsync(kid, from, ct), p => (p.Uid, p.GovernorId), ct);

    /// <summary>Everyone in the alliance on its latest snapshot day, opted-out players left out, with their newest numbers.</summary>
    public async Task<IReadOnlyList<SamplePlayer>> AllianceMembersAsync(long aid, CancellationToken ct)
    {
        var uids = await history.MembersOnLatestDayAsync(aid, ct);
        if (uids.Count == 0)
            return [];
        var latest = await history.LatestAsync(uids.ToList(), ct);
        var rows = latest.Select(kv => new SamplePlayer(kv.Key, kv.Value.GovernorId, kv.Value.Name, kv.Value.AllianceAid, kv.Value.Power, null)).ToList();
        return await VisibleAsync(rows, p => (p.Uid, p.GovernorId), ct);
    }

    public Task<IReadOnlyDictionary<long, IReadOnlyList<Point>>> PowerOfAsync(IReadOnlyCollection<long> uids, DateOnly from, CancellationToken ct) =>
        history.PowerOfAsync(uids, from, ct);

    /// <summary>The power series of the members of an alliance since <paramref name="from"/>, opted-out players left out.</summary>
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<Point>>> MemberPowerAsync(long aid, DateOnly from, CancellationToken ct)
    {
        var all = await history.MemberPowerAsync(aid, from, ct);
        var visible = new Dictionary<long, IReadOnlyList<Point>>();
        foreach (var (uid, series) in all)
        {
            if (!await privacy.IsHiddenAsync(uid, null, ct))
                visible[uid] = series;
        }

        return visible;
    }

    /// <summary>The membership on each day with a complete roster, oldest first.</summary>
    public Task<IReadOnlyList<(DateOnly Day, IReadOnlySet<long> Members)>> RosterDaysAsync(long aid, DateOnly from, CancellationToken ct) =>
        history.RosterDaysAsync(aid, from, ct);

    public Task<IReadOnlyList<AllianceListing>> KingdomAlliancesAsync(int kid, DateOnly from, CancellationToken ct) => store.KingdomAlliancesAsync(kid, from, ct);

    public Task<IReadOnlyDictionary<long, IReadOnlyList<(DateOnly Day, string? Name, long? Power)>>> AllianceSeriesAsync(
        IReadOnlyCollection<long> aids,
        DateOnly from,
        CancellationToken ct
    ) => history.AllianceSeriesAsync(aids, from, ct);

    public Task<IReadOnlyDictionary<long, (IReadOnlyList<Point> Kills, IReadOnlyList<Point> TcLevel)>> SignalsOfAsync(
        IReadOnlyCollection<long> uids,
        DateOnly from,
        CancellationToken ct
    ) => history.SignalsOfAsync(uids, from, ct);

    public Task<IReadOnlyDictionary<(int Kid, string Tag), long>> AidsOfAsync(IReadOnlyCollection<(int Kid, string Tag)> alliances, CancellationToken ct) =>
        history.AidsOfAsync(alliances, ct);

    public Task<BaselineRow?> BaselineAsync(int kid, EntityKind kind, string metric, int windowDays, DateOnly notBefore, CancellationToken ct) =>
        store.BaselineAsync(kid, kind, metric, windowDays, notBefore, ct);

    /// <summary>
    /// The kingdom's stored board (top rows, best first), read from the saved copy only: no API call. Null when no copy exists.
    /// Opted-out players are left out (their ranks are not renumbered: a gap is honest, a shifted rank is not).
    /// </summary>
    public async Task<IReadOnlyList<BoardRow>?> BoardAsync(int kid, string slug, CancellationToken ct)
    {
        if (stored is null)
            return null;
        var copy = await stored.GetAsync(new RanksResource(kid, slug).Key, ct);
        if (copy is not { Status: MightPulseStatus.Ok })
            return null;
        RanksDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<RanksDto>(copy.Json, MightPulseJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }

        var rows = (dto?.Board ?? dto?.Boards?.FirstOrDefault())?.Rows;
        if (rows is null)
            return null;
        var result = new List<BoardRow>();
        foreach (var r in rows.Where(r => r.Uid is not null))
        {
            if (!await privacy.IsHiddenAsync(r.Uid!.Value, r.GovernorId, ct))
                result.Add(new BoardRow(r.Uid.Value, r.GovernorId, r.Rank, r.Score));
        }

        return result;
    }

    private async Task<IReadOnlyList<T>> VisibleAsync<T>(IReadOnlyList<T> rows, Func<T, (long Uid, long? GovernorId)> id, CancellationToken ct)
    {
        var kept = new List<T>(rows.Count);
        foreach (var r in rows)
        {
            var (uid, gid) = id(r);
            if (!await privacy.IsHiddenAsync(uid, gid, ct))
                kept.Add(r);
        }

        return kept;
    }
}
