using System.Collections.Concurrent;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Me;

/// <summary>What the stores say about one signed-in user, before the request's own settings and culture are applied.</summary>
public sealed record MeSnapshot(
    VerificationLevel Level,
    string? Method,
    MeGovernor? Governor,
    MeAlliance? Alliance,
    AllianceRole Role,
    (int Kid, string? Tag)? PersonalHome,
    string? SavedCulture,
    string? SavedTimeZone
);

/// <summary>
/// The per-user memory copy of <see cref="MeSnapshot"/> (<c>me.cache_seconds</c>). A user's copy is dropped on the events that change
/// what Me says about them; a saved site setting drops every copy. Another node catches up within the lifetime.
/// A copy that was being built while an event arrived is never stored (the epoch moved).
/// </summary>
public sealed class MeSnapshotCache(TimeProvider time)
    : IDomainEventHandler<GovernorLinked>,
        IDomainEventHandler<GovernorUnlinked>,
        IDomainEventHandler<GovernorVerified>,
        IDomainEventHandler<GovernorVerificationRevoked>,
        IDomainEventHandler<UserLocaleChanged>,
        IDomainEventHandler<SiteSettingsChanged>
{
    public const int MaxEntries = 10_000;

    private sealed record Entry(MeSnapshot Snapshot, DateTimeOffset Expires);

    private readonly ConcurrentDictionary<long, Entry> _entries = new();
    private long _epoch;
    private readonly object _gate = new();

    /// <summary>Changes whenever something is invalidated; a builder passes the value it saw before reading the stores to <see cref="Set"/>.</summary>
    public long Epoch => Interlocked.Read(ref _epoch);

    public int Count => _entries.Count;

    public bool TryGet(long userId, out MeSnapshot snapshot)
    {
        if (_entries.TryGetValue(userId, out var e) && e.Expires > time.GetUtcNow())
        {
            snapshot = e.Snapshot;
            return true;
        }
        snapshot = null!;
        return false;
    }

    public void Set(long userId, MeSnapshot snapshot, TimeSpan lifetime, long epochSeenBeforeBuilding)
    {
        if (lifetime <= TimeSpan.Zero)
            return;
        // Check and insert under the same lock Invalidate and Clear take, so an invalidation cannot slip in between them.
        lock (_gate)
        {
            if (epochSeenBeforeBuilding != Epoch)
                return;
            if (_entries.Count >= MaxEntries)
                _entries.Clear();
            _entries[userId] = new Entry(snapshot, time.GetUtcNow() + lifetime);
        }
    }

    public void Invalidate(long userId)
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _epoch);
            _entries.TryRemove(userId, out _);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _epoch);
            _entries.Clear();
        }
    }

    public Task HandleAsync(GovernorLinked e, CancellationToken ct) => Done(() => Invalidate(e.UserId));

    public Task HandleAsync(GovernorUnlinked e, CancellationToken ct) => Done(() => Invalidate(e.UserId));

    public Task HandleAsync(GovernorVerified e, CancellationToken ct) => Done(() => Invalidate(e.UserId));

    public Task HandleAsync(GovernorVerificationRevoked e, CancellationToken ct) => Done(() => Invalidate(e.UserId));

    public Task HandleAsync(UserLocaleChanged e, CancellationToken ct) => Done(() => Invalidate(e.UserId));

    public Task HandleAsync(SiteSettingsChanged e, CancellationToken ct) => Done(Clear);

    private static Task Done(Action a)
    {
        a();
        return Task.CompletedTask;
    }
}
