using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>
/// Keeps the home kingdom's data current without waiting for a visitor: the KvK scores every
/// <see cref="SiteSettings.HomeScoresRefreshMinutes"/>, the rest every <see cref="SiteSettings.HomeDataRefreshMinutes"/>, and
/// once a day deletes refresh-log rows past <see cref="SiteSettings.RefreshLogRetentionDays"/>. It ticks every minute. A
/// resource is due when the later of its stored copy's fetch time and this process's last attempt is old enough: the stored
/// time makes a restart catch up, the attempt time stops an unpublished (never stored) resource being asked for every tick.
/// </summary>
public sealed class HomeRefreshJob(
    IMightPulseRefresher refresher,
    StoredResourceStore store,
    ISiteSettingsService settings,
    IMySqlDb db,
    TimeProvider time,
    ILogger<HomeRefreshJob>? logger = null) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan PruneEvery = TimeSpan.FromDays(1);

    private readonly Dictionary<string, DateTimeOffset> _attempts = new(StringComparer.Ordinal);
    private DateTimeOffset? _lastPrune;

    /// <summary>The resources refreshed for the home kingdom: kingdom, alliance (only with a tag), KvK, KvK scores, events.</summary>
    public static IReadOnlyList<MightPulseResource> HomeResources(int kid, string? tag)
    {
        var list = new List<MightPulseResource> { new KingdomResource(kid) };
        if (!string.IsNullOrEmpty(tag)) list.Add(new AllianceResource(kid, tag));
        list.Add(new KvkResource(kid));
        list.Add(new KvkScoresResource(kid));
        list.Add(new EventsResource(kid));
        return list;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Tick, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try { await RunOnceAsync(time.GetUtcNow(), stoppingToken).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger?.LogWarning(ex, "The home refresh tick failed");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    internal async Task RunOnceAsync(DateTimeOffset now, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        await PruneAsync(now, s, ct).ConfigureAwait(false);

        if (s.HomeKingdomId is not { } kid) return;
        var scores = TimeSpan.FromMinutes(s.HomeScoresRefreshMinutes);
        var data = TimeSpan.FromMinutes(s.HomeDataRefreshMinutes);
        foreach (var r in HomeResources(kid, s.HomeAllianceTag))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!await IsDueAsync(r, now, r is KvkScoresResource ? scores : data, ct).ConfigureAwait(false)) continue;
                _attempts[r.Key] = now;
                using var source = ApiCallSource.Use(ApiCallSource.HomeJob);
                await refresher.RefreshAsync(r, CallPriority.Background, null, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Scheduled refresh of {ResourceKey} failed", r.Key);
            }
        }
    }

    private async Task<bool> IsDueAsync(MightPulseResource r, DateTimeOffset now, TimeSpan every, CancellationToken ct)
    {
        var last = (await store.GetAsync(r.Key, ct).ConfigureAwait(false))?.FetchedUtc;
        if (_attempts.TryGetValue(r.Key, out var attempt) && (last is null || attempt > last)) last = attempt;
        return last is null || now - last >= every;
    }

    private async Task PruneAsync(DateTimeOffset now, SiteSettings s, CancellationToken ct)
    {
        if (_lastPrune is { } last && now - last < PruneEvery) return;
        _lastPrune = now; // also when it fails: a failing prune retries tomorrow, not every minute
        try
        {
            await db.ExecuteAsync("DELETE FROM refresh_log WHERE requested_utc < @cutoff",
                new { cutoff = (now - TimeSpan.FromDays(s.RefreshLogRetentionDays)).UtcDateTime }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Pruning the refresh log failed");
        }
    }
}
