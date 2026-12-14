using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>What a change on the My targets page came to. The controller turns it into the notice the page shows.</summary>
public enum TargetChange
{
    Done,
    NotFound,
    RateLimited,
    Invalid,
    GroupLimit,
    NameTaken,
}

/// <summary>The alert rules posted with the edit form: the typed percent (blank = site default) and the kind bits that were ticked.</summary>
public sealed record AlertRulesPost(string? Pct, IReadOnlyList<int> Kinds);

/// <summary>The My targets page and its changes (edit, move, remove, groups). Every call takes the signed-in user's id and touches only their rows.</summary>
public sealed class TargetsService(
    MyTargets mine,
    TargetStore store,
    TargetSummaries summaries,
    TargetCoverage coverage,
    TargetRateGate gate,
    ISettings settings,
    IAccessService access,
    TargetAlertStore alertStore,
    TargetAlertMatcher matcher,
    IDomainEventPublisher events,
    IStringLocalizer<SharedResource> l,
    TimeProvider time
)
{
    public async Task<TargetsPageVm> PageAsync(long userId, TargetsQuery query, string? notice, CancellationToken ct)
    {
        var rows = await summaries.VisibleAsync(await store.ListAsync(userId, ct), ct);
        var deadAfter = await settings.GetAsync(TargetSettings.DeadAfterDays, ct);
        var all = await summaries.BuildAsync(rows, await coverage.RefreshedAsync(ct), deadAfter, ct);

        var groups = await store.GroupsAsync(userId, ct);
        var shown = all
            .Where(i => query.Kind is null || i.Summary.Kind == query.Kind)
            .Where(i => query.GroupId is null || (query.GroupId == 0 ? i.GroupId is null : i.GroupId == query.GroupId))
            .ToList();
        var ordered = TargetSorts.Order(shown, query.Sort, i => i.Summary);

        var size = await settings.GetAsync(TargetSettings.PageSize, ct);
        var request = PageRequest.From(query.Page, size).ClampTo(ordered.Count);
        var page = ordered.Skip((request.Page - 1) * request.Size).Take(request.Size).ToList();

        var existing = groups.Select(g => g.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var suggested = TargetSettings
            .SuggestedNames(await settings.GetAsync(TargetSettings.SuggestedGroups, ct), key => l[key].ResourceNotFound ? null : l[key].Value)
            .Where(n => !existing.Contains(n))
            .ToList();

        return new TargetsPageVm(
            new Paged<TargetItem>(page, request.Page, request.Size, ordered.Count),
            groups,
            all.Count,
            all.Count(i => i.GroupId is null),
            await mine.CapAsync(userId, ct),
            all.Count(i => i.Summary.Kind == TargetKind.Player),
            all.Count(i => i.Summary.Kind == TargetKind.Alliance),
            all.Count(i => i.Summary.Kind == TargetKind.Kingdom),
            query with { Page = request.Page },
            suggested,
            await settings.GetAsync(TargetSettings.NoteMaxChars, ct),
            await settings.GetAsync(TargetSettings.NotePreviewChars, ct),
            await access.CanAsync(HistoryFeatures.Watchlist, ct),
            notice,
            await AlertsAsync(userId, all.ToDictionary(i => i.Summary.Id, i => i.Summary.Title), ct)
        );
    }

    private const int DigestRead = 200;

    /// <summary>
    /// The alerts panel (newest <c>targets.alerts_panel_rows</c>, unread apart from read; roster alerts cut to the daily cap with an "and n more" line)
    /// and each target's alert rules. 0 rows hides the panel; the edit sheet still gets the rules.
    /// </summary>
    private async Task<TargetAlertsVm> AlertsAsync(long userId, IReadOnlyDictionary<long, string> titles, CancellationToken ct)
    {
        var rows = await settings.GetAsync(TargetSettings.AlertsPanelRows, ct);
        IReadOnlyList<ChangeRowVm> fresh = [];
        IReadOnlyList<ChangeRowVm> older = [];
        var unread = 0;
        if (rows > 0)
        {
            // The roster alerts are summed up before the panel size applies (a hundred roster changes are "and 90 more", not "and 10 more", and do
            // not crowd out other targets' alerts), so the newest alerts are read in bulk (the most IMyTargets.AlertsAsync gives) and cut after the digest.
            var alerts = await mine.AlertsAsync(null, DigestRead, titles, ct);
            var lines = TargetAlertDigest.Limit(TargetAlertDigest.Build(alerts, await settings.GetAsync(TargetSettings.AlertRosterMaxPerDay, ct)), rows);
            fresh = lines.Where(x => x.Alert.ReadUtc is null).Select(x => TargetAlertText.Row(l, x)).ToList();
            older = lines.Where(x => x.Alert.ReadUtc is not null).Select(x => TargetAlertText.Row(l, x)).ToList();
            // The chip counts every unread alert, not only those in the panel; never fewer than the panel shows (opted-out ones are dropped from the rows only).
            unread = fresh.Count > 0 ? Math.Max(fresh.Count, await store.UnreadAlertsAsync(userId, ct)) : 0;
        }

        return new TargetAlertsVm(
            rows > 0,
            unread,
            fresh,
            older,
            await alertStore.SettingsAsync(userId, ct),
            await settings.GetAsync(TargetSettings.AlertPctDefault, ct),
            await settings.GetAsync(TargetSettings.AlertPctMin, ct),
            await settings.GetAsync(TargetSettings.AlertPctMax, ct)
        );
    }

    /// <summary>Saves the note, the group (an existing one, or a new name) and the alert switch of one target.</summary>
    public async Task<TargetChange> EditAsync(long userId, long id, string? note, long? groupId, string? newGroupName, bool alertEnabled, CancellationToken ct, AlertRulesPost? rules = null)
    {
        if (await store.GetAsync(userId, id, ct) is not { } target)
            return TargetChange.NotFound;
        if (!gate.TryTake(userId))
            return TargetChange.RateLimited;
        // The member's own alert rules (S4-k) are checked before anything is saved, so a bad percent changes nothing.
        decimal? pct = null;
        var mask = 0;
        if (rules is not null)
        {
            var parsed = TargetAlertRules.ParsePct(rules.Pct, await settings.GetAsync(TargetSettings.AlertPctMin, ct), await settings.GetAsync(TargetSettings.AlertPctMax, ct));
            if (!parsed.Ok)
                return TargetChange.Invalid;
            pct = parsed.Value;
            mask = TargetAlertKinds.MaskOf(target.Kind, rules.Kinds);
        }

        var group = await GroupAsync(userId, groupId, newGroupName, ct);
        if (group.Failed)
            return TargetChange.GroupLimit;
        var noteMax = await settings.GetAsync(TargetSettings.NoteMaxChars, ct);
        await store.UpdateAsync(userId, id, TargetKeys.CleanNote(note, noteMax) ?? (noteMax == 0 ? target.Note : null), group.Id, alertEnabled, ct);
        if (rules is not null)
            await alertStore.SetSettingsAsync(userId, id, pct, mask, time.GetUtcNow().UtcDateTime, ct);
        matcher.Invalidate();
        return TargetChange.Done;
    }

    /// <summary>Moves one target to a group (null: ungrouped).</summary>
    public async Task<TargetChange> MoveAsync(long userId, long id, long? groupId, string? newGroupName, CancellationToken ct)
    {
        if (await store.GetAsync(userId, id, ct) is null)
            return TargetChange.NotFound;
        if (!gate.TryTake(userId))
            return TargetChange.RateLimited;
        var group = await GroupAsync(userId, groupId, newGroupName, ct);
        if (group.Failed)
            return TargetChange.GroupLimit;
        await store.SetGroupAsync(userId, id, group.Id, ct);
        return TargetChange.Done;
    }

    public async Task<TargetChange> RemoveAsync(long userId, long id, CancellationToken ct)
    {
        if (await store.GetAsync(userId, id, ct) is not { } target)
            return TargetChange.NotFound;
        if (!gate.TryTake(userId))
            return TargetChange.RateLimited;
        if (await store.DeleteAsync(userId, id, ct) > 0)
            await events.PublishAsync(new TargetRemoved(userId, id, target.Kind, target.Key, time.GetUtcNow().UtcDateTime), ct);
        return TargetChange.Done;
    }

    public async Task<TargetChange> CreateGroupAsync(long userId, string? name, CancellationToken ct)
    {
        if (TargetKeys.CleanGroupName(name) is not { } clean)
            return TargetChange.Invalid;
        if (!gate.TryTake(userId))
            return TargetChange.RateLimited;
        return await store.EnsureGroupAsync(userId, clean, await settings.GetAsync(TargetSettings.GroupsMaxPerUser, ct), ct) is null ? TargetChange.GroupLimit : TargetChange.Done;
    }

    public async Task<TargetChange> RenameGroupAsync(long userId, long groupId, string? name, CancellationToken ct)
    {
        if (TargetKeys.CleanGroupName(name) is not { } clean)
            return TargetChange.Invalid;
        if (!await store.GroupOwnedAsync(userId, groupId, ct))
            return TargetChange.NotFound;
        if (!gate.TryTake(userId))
            return TargetChange.RateLimited;
        return await store.RenameGroupAsync(userId, groupId, clean, ct) ? TargetChange.Done : TargetChange.NameTaken;
    }

    public async Task<TargetChange> DeleteGroupAsync(long userId, long groupId, CancellationToken ct)
    {
        if (!await store.GroupOwnedAsync(userId, groupId, ct))
            return TargetChange.NotFound;
        if (!gate.TryTake(userId))
            return TargetChange.RateLimited;
        await store.DeleteGroupAsync(userId, groupId, ct);
        return TargetChange.Done;
    }

    public Task<int> MarkAlertsReadAsync(long userId, CancellationToken ct) => store.MarkAlertsReadAsync(userId, ct);

    private async Task<(long? Id, bool Failed)> GroupAsync(long userId, long? groupId, string? newName, CancellationToken ct)
    {
        var wantsNew = TargetKeys.CleanGroupName(newName) is not null;
        var id = await mine.ResolveGroupAsync(userId, groupId, newName, ct);
        return (id, wantsNew && id is null);
    }
}
