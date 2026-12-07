using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Changelog;

/// <summary>
/// The entries the dots read: published entries dated inside the dot window, cached in memory for <c>changelog.cache_seconds</c>
/// (0 reads every time). It looks a little past now, so a scheduled entry becomes visible without a new read. A save, a delete and
/// <see cref="ChangelogEntryPublished"/> clear it at once on this node (other nodes see the change when their copy expires).
/// </summary>
public sealed class ChangelogWindow(ChangelogStore store, ISettings settings, TimeProvider time) : IDomainEventHandler<ChangelogEntryPublished>
{
    private sealed record Cached(IReadOnlyList<DotEntry> Entries, DateTime FetchedUtc, int DotDays, int Seconds);

    private volatile Cached? _cached;

    public void Invalidate() => _cached = null;

    public Task HandleAsync(ChangelogEntryPublished e, CancellationToken ct)
    {
        Invalidate();
        return Task.CompletedTask;
    }

    /// <summary>The entries in the window. Nothing is read when dots are off (<c>changelog.dot_days</c> 0).</summary>
    public async Task<IReadOnlyList<DotEntry>> GetAsync(CancellationToken ct)
    {
        var dotDays = await settings.GetAsync(ChangelogSettings.DotDays, ct).ConfigureAwait(false);
        if (dotDays <= 0)
            return [];
        var seconds = await settings.GetAsync(ChangelogSettings.CacheSeconds, ct).ConfigureAwait(false);
        var now = time.GetUtcNow().UtcDateTime;
        if (_cached is { } c && c.DotDays == dotDays && c.Seconds == seconds && now - c.FetchedUtc < TimeSpan.FromSeconds(seconds) && now >= c.FetchedUtc)
            return c.Entries;

        // Look ahead by the cache lifetime (and a minute for the publish job's tick), so an entry that comes due while the list is cached shows.
        var entries = await store.WindowAsync(now.AddDays(-dotDays), now.AddSeconds(seconds + 60), ct).ConfigureAwait(false);
        _cached = new Cached(entries, now, dotDays, seconds);
        return entries;
    }
}
