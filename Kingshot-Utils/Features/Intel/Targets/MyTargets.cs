using System.Globalization;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// What other features use of My targets (spec S4 §6.3): S3 pins the top few, Home shows the alerts, the pages ask whether something is tracked.
/// The shape is fixed by the spec; S4-k (alerts) and S9-d (Home) read it.
/// </summary>
public interface IMyTargets
{
    /// <summary>The signed-in user's targets, the ones with the newest change first (then the newest added). Empty when signed out or not allowed.</summary>
    Task<IReadOnlyList<TargetSummary>> TopAsync(int count, CancellationToken ct = default);

    Task<bool> IsTrackedAsync(TargetKind kind, string key, CancellationToken ct = default);

    /// <summary>Tracks something: limits, privacy and duplicates are decided here, so every caller gets the same answer.</summary>
    Task<TargetResult> AddAsync(TargetRequest request, CancellationToken ct = default);

    /// <summary>The user's alerts, newest first. Alerts about opted-out players and changes that are gone are left out.</summary>
    Task<IReadOnlyList<TargetAlert>> AlertsAsync(DateTimeOffset? since, int take, CancellationToken ct = default);

    /// <summary>Whether the signed-in user tracks anything at all (one count, no list built). False when signed out or not allowed.</summary>
    Task<bool> HasAnyAsync(CancellationToken ct = default);
}

/// <summary>Counts for the quota planner (S2 <c>QuotaFacts.TargetsTotal</c>).</summary>
public interface ITargetStats
{
    /// <summary>Distinct players, alliances and kingdoms tracked by anyone; the owner's Featured entries are included.</summary>
    Task<TargetCounts> DistinctTrackedAsync(CancellationToken ct = default);
}

[ListsPlayers(PrivacySurface.Target)]
public sealed class MyTargets(
    TargetStore store,
    TargetSummaries summaries,
    TargetRateGate gate,
    IMeAccessor me,
    IAccessService access,
    ISettings settings,
    PlanService plans,
    IPlayerPrivacy privacy,
    HistoryStore historyStore,
    IChangeFeed changeFeed,
    IDomainEventPublisher events,
    TimeProvider time
) : IMyTargets
{
    public const string FeatureKey = "intel.targets";

    private async Task<long?> UserIdAsync(CancellationToken ct) => (await me.GetAsync(ct)) is { IsSignedIn: true, UserId: { } id } ? id : null;

    public async Task<IReadOnlyList<TargetSummary>> TopAsync(int count, CancellationToken ct = default)
    {
        if (count <= 0 || await UserIdAsync(ct) is not { } userId || !await access.CanAsync(FeatureKey, ct))
            return [];
        var rows = await summaries.VisibleAsync(await store.ListAsync(userId, ct), ct);
        var deadAfter = await settings.GetAsync(TargetSettings.DeadAfterDays, ct);
        var items = await summaries.BuildAsync(rows, null, deadAfter, ct);
        return items
            .Select(i => i.Summary)
            .OrderBy(s => s.LastChangeDay is null)
            .ThenByDescending(s => s.LastChangeDay)
            .ThenByDescending(s => s.Id)
            .Take(count)
            .ToList();
    }

    public async Task<bool> HasAnyAsync(CancellationToken ct = default) =>
        await UserIdAsync(ct) is { } userId && await access.CanAsync(FeatureKey, ct) && await store.CountAsync(userId, ct) > 0;

    public async Task<bool> IsTrackedAsync(TargetKind kind, string key, CancellationToken ct = default)
    {
        if (await UserIdAsync(ct) is not { } userId || TargetKeys.Normalise(kind, key) is not { } target)
            return false;
        return await store.FindAsync(userId, kind, target.Key, ct) is not null;
    }

    public Task<TargetResult> AddAsync(TargetRequest request, CancellationToken ct = default) => AddCoreAsync(request, true, ct);

    private async Task<TargetResult> AddCoreAsync(TargetRequest request, bool takeRateToken, CancellationToken ct)
    {
        if (await UserIdAsync(ct) is not { } userId)
            return new TargetResult(TargetOutcome.NotSignedIn);
        if (!await access.CanAsync(FeatureKey, ct))
            return new TargetResult(TargetOutcome.NotAllowed);
        if (TargetKeys.Normalise(request.Kind, request.Key) is not { } target)
            return new TargetResult(TargetOutcome.Invalid);

        var cap = await CapAsync(userId, ct);
        if (await store.FindAsync(userId, target.Kind, target.Key, ct) is { } existing)
            return new TargetResult(TargetOutcome.AlreadyTracked, existing.Id, cap);

        long? uid = null, aid = null;
        if (target.Kind == TargetKind.Player)
        {
            uid = await historyStore.UidOfGovernorAsync(long.Parse(target.GovernorId!, NumberStyles.None, CultureInfo.InvariantCulture), ct);
            if (await privacy.IsOptedOutAsync(new PlayerRef(target.GovernorId, uid?.ToString(CultureInfo.InvariantCulture)), ct))
                return new TargetResult(TargetOutcome.OptedOut);
        }
        else if (target.Kind == TargetKind.Alliance)
            aid = await historyStore.AidOfAsync(target.Kid!.Value, target.Tag!, ct);

        if (takeRateToken && !gate.TryTake(userId))
            return new TargetResult(TargetOutcome.RateLimited, Cap: cap);

        var noteMax = await settings.GetAsync(TargetSettings.NoteMaxChars, ct);
        var note = TargetKeys.CleanNote(request.Note, noteMax);
        var groupId = await ResolveGroupAsync(userId, request.GroupId, request.NewGroupName, ct);
        var id = await store.InsertAsync(userId, target, uid, aid, groupId, note, cap, ct);
        if (id is null)
        {
            // Lost a race: either someone added the same target a moment ago, or the cap was filled.
            return await store.FindAsync(userId, target.Kind, target.Key, ct) is { } again
                ? new TargetResult(TargetOutcome.AlreadyTracked, again.Id, cap)
                : new TargetResult(TargetOutcome.CapReached, Cap: cap);
        }

        await events.PublishAsync(new TargetAdded(userId, id.Value, target.Kind, target.Key, time.GetUtcNow().UtcDateTime), ct);
        return new TargetResult(TargetOutcome.Added, id, cap);
    }

    /// <summary>
    /// "Track selected": adds up to <c>targets.add_many_max</c> of the keys (the rest are ignored), each validated like a single add, until the user's cap.
    /// Takes one rate token for the whole post, not one per row.
    /// </summary>
    public async Task<AddManyResult?> AddManyAsync(TargetKind kind, IEnumerable<string> keys, CancellationToken ct = default)
    {
        if (await UserIdAsync(ct) is not { } userId || !await access.CanAsync(FeatureKey, ct))
            return null;
        if (!gate.TryTake(userId))
            return null;
        var max = await settings.GetAsync(TargetSettings.AddManyMax, ct);
        int added = 0, already = 0, notFit = 0, invalid = 0;
        foreach (var key in keys.Take(max))
        {
            var result = await AddCoreAsync(new TargetRequest(kind, key), false, ct);
            switch (result.Outcome)
            {
                case TargetOutcome.Added: added++; break;
                case TargetOutcome.AlreadyTracked: already++; break;
                case TargetOutcome.CapReached: notFit++; break;
                default: invalid++; break;
            }
        }

        return new AddManyResult(added, already, notFit, invalid);
    }

    /// <summary>The group the user picked (their own only) or the one they named (created below their group limit); null when neither.</summary>
    public async Task<long?> ResolveGroupAsync(long userId, long? groupId, string? newName, CancellationToken ct)
    {
        if (TargetKeys.CleanGroupName(newName) is { } name)
            return await store.EnsureGroupAsync(userId, name, await settings.GetAsync(TargetSettings.GroupsMaxPerUser, ct), ct);
        if (groupId is > 0 && await store.GroupOwnedAsync(userId, groupId.Value, ct))
            return groupId;
        return null;
    }

    /// <summary>The most targets this user may hold: the site cap, or the larger value their plan names.</summary>
    public async Task<int> CapAsync(long userId, CancellationToken ct)
    {
        var siteCap = await settings.GetAsync(TargetSettings.MaxPerUser, ct);
        var byPlan = await settings.GetAsync(TargetSettings.MaxPerUserByPlan, ct);
        var plan = await plans.EffectiveFor(userId, ct);
        return TargetSettings.CapFor(siteCap, byPlan, plan.Key);
    }

    public Task<IReadOnlyList<TargetAlert>> AlertsAsync(DateTimeOffset? since, int take, CancellationToken ct = default) => AlertsAsync(since, take, null, ct);

    /// <summary>
    /// The alerts, given the titles of the user's visible targets when the caller has just built that list (the page has), so it is not built twice.
    /// The events behind the alerts are read in one query, not one per alert.
    /// </summary>
    public async Task<IReadOnlyList<TargetAlert>> AlertsAsync(DateTimeOffset? since, int take, IReadOnlyDictionary<long, string>? knownTitles, CancellationToken ct = default)
    {
        if (take <= 0 || await UserIdAsync(ct) is not { } userId || !await access.CanAsync(FeatureKey, ct))
            return [];
        var stored = await store.AlertsAsync(userId, since?.UtcDateTime, take, ct);
        if (stored.Count == 0)
            return [];
        var titles = knownTitles;
        if (titles is null)
        {
            var rows = await store.ListAsync(userId, ct);
            titles = (await summaries.BuildAsync(await summaries.VisibleAsync(rows, ct), null, 0, ct)).ToDictionary(i => i.Summary.Id, i => i.Summary.Title);
        }

        var changes = await changeFeed.ByIdsAsync(stored.Where(a => a.EventId is not null).Select(a => a.EventId!.Value), ct);
        var alerts = new List<TargetAlert>(stored.Count);
        foreach (var a in stored)
        {
            if (!titles.TryGetValue(a.TargetId, out var title))
                continue; // the target is gone or opted out
            ChangeEventVm? change = null;
            if (a.EventId is { } eventId && !changes.TryGetValue(eventId, out change))
                continue; // the event was deleted, or it is about someone who opted out

            alerts.Add(
                new TargetAlert(
                    a.Id,
                    a.TargetId,
                    new DateTimeOffset(a.CreatedUtc, TimeSpan.Zero),
                    a.ReadUtc is { } read ? new DateTimeOffset(read, TimeSpan.Zero) : null,
                    a.Kind,
                    a.Key,
                    title,
                    change is null ? TargetAlertKinds.PowerSwing : TargetAlertKinds.OfEvent(change.Kind),
                    change,
                    a.Pct,
                    a.Delta,
                    change is null ? a.Kid : null,
                    change?.Severity ?? 1
                )
            );
        }

        return alerts;
    }

}
