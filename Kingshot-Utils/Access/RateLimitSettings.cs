using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Access;

/// <summary>
/// The site settings the rate limiters read on every request, kept in memory so a limiter never waits for the database.
/// A saved change arrives through <see cref="SiteSettingsChanged"/>. A copy older than <see cref="RefreshAfter"/> (at
/// start-up, or after a failed read) is reloaded in the background, one read at a time. Until the first read the built-in
/// defaults apply.
/// </summary>
public sealed class RateLimitSettings(ISiteSettingsService settings, TimeProvider time, ILogger<RateLimitSettings> logger)
    : IDomainEventHandler<SiteSettingsChanged>
{
    public static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(30);

    private sealed record Snapshot(SiteSettings Settings, DateTimeOffset LoadedAt);

    private volatile Snapshot _snapshot = new(new SiteSettings(), DateTimeOffset.MinValue);
    private long _version;
    private int _refreshing;

    /// <summary>The current settings. Never waits on the database: a stale copy starts a background reload instead.</summary>
    public SiteSettings Current
    {
        get
        {
            var snapshot = _snapshot;
            if (time.GetUtcNow() - snapshot.LoadedAt > RefreshAfter && Interlocked.CompareExchange(ref _refreshing, 1, 0) == 0)
                _ = RefreshAsync();
            return snapshot.Settings;
        }
    }

    public Task HandleAsync(SiteSettingsChanged e, CancellationToken ct)
    {
        Interlocked.Increment(ref _version);
        _snapshot = new Snapshot(e.Settings, time.GetUtcNow());
        return Task.CompletedTask;
    }

    private async Task RefreshAsync()
    {
        try
        {
            var before = Volatile.Read(ref _version);
            var loaded = await settings.GetAsync(CancellationToken.None);
            // A save that landed while the read was running is newer than what the read returned.
            if (Volatile.Read(ref _version) == before)
                _snapshot = new Snapshot(loaded, time.GetUtcNow());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Rate limit settings could not be read; the last values stay in force");
            _snapshot = new Snapshot(_snapshot.Settings, time.GetUtcNow()); // retry after RefreshAfter, not on every request
        }
        finally
        {
            Interlocked.Exchange(ref _refreshing, 0);
        }
    }
}
