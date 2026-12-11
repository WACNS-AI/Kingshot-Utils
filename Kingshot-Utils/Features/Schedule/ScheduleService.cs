using System.Globalization;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>
/// The merged schedule: asks every source (in parallel), merges owner events with the API events that stand for the same thing, applies
/// state from the clock, sorts, and cuts to the limit. A source that fails is logged and left out; the result says <c>Partial</c>.
/// Reads stored data only: it never causes an API call.
/// </summary>
public sealed class ScheduleService(
    IEnumerable<IScheduleSource> sources,
    ISettings settings,
    TimeProvider time,
    EventStore events,
    SignupService signups,
    BearHuntStore hunts,
    ILogger<ScheduleService>? logger = null
) : IScheduleService
{
    private sealed record Rules(int MaxItems, int WindowDaysMax, TimeSpan DefaultDuration, TimeSpan Tolerance, bool ApiTimeWins, IReadOnlyDictionary<ScheduleKind, int> Ranks);

    private async Task<Rules> RulesAsync(CancellationToken ct) =>
        new(
            await settings.GetAsync(ScheduleSettings.MaxItems, ct),
            await settings.GetAsync(ScheduleSettings.WindowDaysMax, ct),
            TimeSpan.FromMinutes(await settings.GetAsync(ScheduleSettings.DefaultDurationMinutes, ct)),
            TimeSpan.FromMinutes(await settings.GetAsync(ScheduleSettings.DedupeToleranceMinutes, ct)),
            await settings.GetAsync(ScheduleSettings.ApiTimeWins, ct),
            ScheduleSettings.KindRanks(await settings.GetAsync(ScheduleSettings.KindOrder, ct))
        );

    public Task<ScheduleResult> GetAsync(ScheduleQuery q, CancellationToken ct) => GetCoreAsync(q, clampWindow: true, unlimited: false, ct);

    private async Task<ScheduleResult> GetCoreAsync(ScheduleQuery q, bool clampWindow, bool unlimited, CancellationToken ct)
    {
        var rules = await RulesAsync(ct);
        unlimited |= q.Uncut;
        var now = time.GetUtcNow().UtcDateTime;
        var from = DateTime.SpecifyKind(q.FromUtc, DateTimeKind.Utc);
        var to = DateTime.SpecifyKind(q.ToUtc, DateTimeKind.Utc);
        if (clampWindow && to - from > TimeSpan.FromDays(rules.WindowDaysMax))
            to = from.AddDays(rules.WindowDaysMax);
        var limit = Math.Max(1, q.Limit ?? rules.MaxItems);
        var asked = sources.Where(s => q.Kinds is null || q.Kinds.Contains(s.Kind)).ToList();
        var ages = asked.ToDictionary(s => s.Kind, _ => (DateTimeOffset?)null);
        if (to <= from)
            return new ScheduleResult([], false, ages);

        // A governor filter or a key look-up drops items after the sources answered, so the sources must not cut first.
        var sub = q with { FromUtc = from, ToUtc = to, Limit = unlimited || !string.IsNullOrWhiteSpace(q.GovernorId) ? null : limit };
        var answers = await Task.WhenAll(asked.Select(s => AskAsync(s, sub, ct)));

        var partial = false;
        var all = new List<ScheduleItem>();
        foreach (var (source, answer) in asked.Zip(answers))
        {
            partial |= answer is null || answer.Unavailable;
            if (answer is null)
                continue;
            ages[source.Kind] = answer.DataTime;
            all.AddRange(answer.Items);
        }

        var merged = Merge(all, rules);
        var shown = new List<ScheduleItem>();
        foreach (var item in merged)
        {
            var stated = item with { State = StateOf(item, now, rules.DefaultDuration) };
            if (!q.IncludeEnded && stated.State is ScheduleState.Ended or ScheduleState.Cancelled)
                continue;
            shown.Add(stated);
        }

        if (!string.IsNullOrWhiteSpace(q.GovernorId))
            shown = await MineAsync(shown, q.GovernorId, ct);

        var sorted = shown
            .OrderBy(i => i.StartsUtc)
            .ThenBy(i => rules.Ranks.GetValueOrDefault(i.Kind, int.MaxValue))
            .ThenBy(i => i.Key, StringComparer.Ordinal)
            .Take(unlimited ? int.MaxValue : limit)
            .ToList();
        return new ScheduleResult(sorted, partial, ages);
    }

    private async Task<ScheduleSourceResult?> AskAsync(IScheduleSource source, ScheduleQuery q, CancellationToken ct)
    {
        try
        {
            return await source.ReadAsync(q, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "The {Kind} schedule source failed; the schedule is partial", source.Kind);
            return null;
        }
    }

    /// <summary>Cancelled stays cancelled; otherwise live between start and end (a missing end is the default duration), ended after.</summary>
    internal static ScheduleState StateOf(ScheduleItem item, DateTime now, TimeSpan defaultDuration)
    {
        if (item.State == ScheduleState.Cancelled)
            return ScheduleState.Cancelled;
        var end = item.EndsUtc ?? item.StartsUtc + defaultDuration;
        if (now >= end)
            return ScheduleState.Ended;
        return now >= item.StartsUtc ? ScheduleState.Live : ScheduleState.Upcoming;
    }

    /// <summary>
    /// Two items are one when they stand for the same event type (the owner event's type, or the type the API event's name maps to; or the
    /// API link an owner event adopted) and start within the tolerance. The owner item keeps title, sign-up and id; the API times win when the
    /// setting says so.
    /// </summary>
    private static List<ScheduleItem> Merge(List<ScheduleItem> items, Rules rules)
    {
        var owners = items.Where(i => i.Kind == ScheduleKind.OwnerEvent && i.State != ScheduleState.Cancelled).OrderBy(i => i.StartsUtc).ThenBy(i => i.Key, StringComparer.Ordinal).ToList();
        var apis = items.Where(i => i.Kind == ScheduleKind.ApiEvent).ToList();
        if (owners.Count == 0 || apis.Count == 0)
            return items;

        var taken = new HashSet<ScheduleItem>();
        var replaced = new Dictionary<ScheduleItem, ScheduleItem>();
        foreach (var owner in owners)
        {
            var match = apis
                .Where(a => !taken.Contains(a) && Same(owner, a) && (a.StartsUtc - owner.StartsUtc).Duration() <= rules.Tolerance)
                .OrderBy(a => (a.StartsUtc - owner.StartsUtc).Duration())
                .ThenBy(a => a.Key, StringComparer.Ordinal)
                .FirstOrDefault();
            if (match is null)
                continue;
            taken.Add(match);
            replaced[owner] = rules.ApiTimeWins
                ? owner with
                {
                    StartsUtc = match.StartsUtc,
                    EndsUtc = match.EndsUtc ?? (owner.EndsUtc is { } oe ? match.StartsUtc + (oe - owner.StartsUtc) : null),
                    Kid = match.Kid ?? owner.Kid,
                    Category = owner.Category ?? match.Category,
                    AlsoFrom = [.. owner.AlsoFrom, ScheduleKind.ApiEvent],
                    AlsoKeys = [.. owner.AlsoKeys, match.Key],
                }
                : owner with
                {
                    Kid = match.Kid ?? owner.Kid,
                    Category = owner.Category ?? match.Category,
                    AlsoFrom = [.. owner.AlsoFrom, ScheduleKind.ApiEvent],
                    AlsoKeys = [.. owner.AlsoKeys, match.Key],
                };
        }

        return items.Where(i => !taken.Contains(i)).Select(i => replaced.GetValueOrDefault(i, i)).ToList();
    }

    private static bool Same(ScheduleItem owner, ScheduleItem api)
    {
        if (owner.EventTypeId is { } t && api.EventTypeId == t)
            return true;
        return owner.ApiNameKey is { Length: > 0 } name && owner.Kid == api.Kid && name == ScheduleKeys.ApiNameOf(api.Key);
    }

    private async Task<List<ScheduleItem>> MineAsync(List<ScheduleItem> items, string governorId, CancellationToken ct)
    {
        var ids = items.Where(i => i.EventId is not null).Select(i => i.EventId!.Value).Distinct().ToList();
        var mine = await signups.EventIdsOfGovernorAsync(governorId, ids, ct);
        return items.Where(i => i.EventId is { } id && mine.Contains(id)).ToList();
    }

    public async Task<ScheduleItem?> FindAsync(string itemKey, CancellationToken ct)
    {
        if (ScheduleKeys.KindOf(itemKey) is not { } kind)
            return null;
        var rules = await RulesAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var half = TimeSpan.FromHours(12);
        DateTime from;
        DateTime to;
        int? kid = null;
        HashSet<ScheduleKind> kinds;

        switch (kind)
        {
            case ScheduleKind.ApiEvent or ScheduleKind.DailyReset
                when ScheduleKeys.StartOf(itemKey) is { } start:
                // An item far outside the schedule window is not listed, so it is not found either.
                if ((start - now).Duration() > TimeSpan.FromDays(rules.WindowDaysMax))
                    return null;
                (from, to) = (start - half, start + half);
                // An API event may be folded into the owner event that stands for it.
                kinds = kind == ScheduleKind.ApiEvent ? [ScheduleKind.ApiEvent, ScheduleKind.OwnerEvent] : [kind];
                kid = kind == ScheduleKind.ApiEvent ? ScheduleKeys.KidOf(itemKey) : null;
                break;
            case ScheduleKind.OwnerEvent:
                var window = await EventWindowAsync(itemKey, ct);
                if (window is not { } w)
                    return null;
                (from, to) = (w.Start - half, w.Start + half);
                kinds = [ScheduleKind.OwnerEvent, ScheduleKind.ApiEvent];
                kid = w.Kid;
                break;
            case ScheduleKind.BearHunt:
                if (!long.TryParse(itemKey.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var huntId) || await hunts.GetAsync(huntId, ct) is not { } hunt)
                    return null;
                (from, to) = (hunt.HuntUtc - half, hunt.HuntUtc + half);
                kinds = [ScheduleKind.BearHunt, ScheduleKind.OwnerEvent];
                break;
            case ScheduleKind.KvkDay:
                kid = ScheduleKeys.KidOf(itemKey);
                (from, to) = (now.AddDays(-rules.WindowDaysMax / 2.0), now.AddDays(rules.WindowDaysMax / 2.0));
                kinds = [ScheduleKind.KvkDay];
                break;
            default:
                return null;
        }

        var result = await GetCoreAsync(new ScheduleQuery(from, to, kinds, kid, null, null, rules.MaxItems, IncludeEnded: true), clampWindow: false, unlimited: true, ct);
        return result.Items.FirstOrDefault(i => i.Key == itemKey || i.AlsoKeys.Contains(itemKey));
    }

    private async Task<(DateTime Start, int? Kid)?> EventWindowAsync(string key, CancellationToken ct)
    {
        if (ScheduleKeys.StartOf(key) is { } virtualStart)
            return (virtualStart, null);
        if (!long.TryParse(key.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || await events.GetAsync(id, ct) is not { } e)
            return null;
        return (e.StartsUtc, e.ApiKid);
    }

    public async Task<ScheduleItem?> NextAsync(ScheduleKind? kind, int? kid, CancellationToken ct)
    {
        var rules = await RulesAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        HashSet<ScheduleKind>? kinds = kind is { } k ? [k] : null;
        var result = await GetAsync(new ScheduleQuery(now, now.AddDays(rules.WindowDaysMax), kinds, kid), ct);
        return result.Items.FirstOrDefault(i => i.State == ScheduleState.Upcoming);
    }

    public async Task<ScheduleItem?> LiveNowAsync(int? kid, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var result = await GetAsync(new ScheduleQuery(now, now.AddMinutes(1), null, kid), ct);
        return result.Items.FirstOrDefault(i => i.State == ScheduleState.Live);
    }
}
