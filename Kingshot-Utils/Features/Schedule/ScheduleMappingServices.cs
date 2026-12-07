using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>
/// The mapping's answer to "which owner event type is this API event": the first enabled mapping that matches. The list is kept for
/// <c>schedule.mapping_cache_seconds</c> so a schedule page does not read the table once per event; the admin page drops it on every change.
/// </summary>
public sealed class MappingApiEventTypeResolver(ScheduleMappingStore store, ISettings settings, TimeProvider time) : IApiEventTypeResolver
{
    private readonly object _gate = new();
    private IReadOnlyList<ScheduleMapping>? _cached;
    private DateTimeOffset _loadedAt;

    public async Task<long?> ResolveAsync(int kid, string nameKey, string? category, CancellationToken ct) =>
        MappingMatcher.First(await EnabledAsync(ct), nameKey, category)?.EventTypeId;

    /// <summary>The first matching mapping itself (the job needs its flags and lead), or null.</summary>
    public async Task<ScheduleMapping?> MatchAsync(string nameKey, string? category, CancellationToken ct) =>
        MappingMatcher.First(await EnabledAsync(ct), nameKey, category);

    public void Invalidate()
    {
        lock (_gate)
            _cached = null;
    }

    private async Task<IReadOnlyList<ScheduleMapping>> EnabledAsync(CancellationToken ct)
    {
        var ttl = TimeSpan.FromSeconds(await settings.GetAsync(ScheduleSettings.MappingCacheSeconds, ct));
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (_cached is { } hit && now - _loadedAt < ttl)
                return hit;
        }

        var fresh = await store.EnabledAsync(ct);
        lock (_gate)
        {
            _cached = fresh;
            _loadedAt = now;
        }

        return fresh;
    }
}

/// <summary>The unmapped names, for the owner hint and the "needs you" list: names seen lately that no enabled mapping matches (a mapping added since leaves the list at once).</summary>
public sealed class ScheduleMappingQueue(ScheduleMappingStore store, ISettings settings, TimeProvider time) : IScheduleMappingQueue
{
    public async Task<int> CountUnmappedAsync(CancellationToken ct) => (await OpenAsync(ct)).Count;

    public async Task<Paged<UnmappedEvent>> ListUnmappedAsync(PageRequest page, CancellationToken ct)
    {
        var all = await OpenAsync(ct);
        page = page.ClampTo(all.Count);
        return Paged<UnmappedEvent>.Of(all.Skip(page.Offset).Take(page.Size).ToList(), all.Count, page);
    }

    private async Task<IReadOnlyList<UnmappedEvent>> OpenAsync(CancellationToken ct)
    {
        var since = time.GetUtcNow().UtcDateTime.AddDays(-await settings.GetAsync(ScheduleSettings.UnmappedWindowDays, ct));
        var mappings = await store.EnabledAsync(ct);
        return (await store.UnmappedSinceAsync(since, ct)).Where(u => MappingMatcher.First(mappings, u.NameKey, null) is null).ToList();
    }
}
