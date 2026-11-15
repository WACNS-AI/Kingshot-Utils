using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>
/// Keeps the home kingdom's data current without waiting for a visitor: the KvK scores every
/// <see cref="SiteSettings.HomeScoresRefreshMinutes"/> while a KvK battle day is running (from the stored scores' day
/// windows, widened by <see cref="SiteSettings.KvkGraceMinutes"/>) and every <see cref="SiteSettings.HomeScoresIdleMinutes"/>
/// otherwise (0: never), the rest every <see cref="SiteSettings.HomeDataRefreshMinutes"/>, all within the background daily
/// budget (<see cref="SiteSettings.BackgroundMaxCallsPerDay"/>), and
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
    ILogger<HomeRefreshJob>? logger = null,
    ApiCallLog? callLog = null,
    Jobs.IJobLeadership? leadership = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan PruneEvery = TimeSpan.FromDays(1);

    private readonly Dictionary<string, DateTimeOffset> _attempts = new(StringComparer.Ordinal);
    private DateTimeOffset? _lastPrune;

    /// <summary>The resources refreshed for the home kingdom: kingdom, alliance (only with a tag), KvK, KvK scores, events.</summary>
    public static IReadOnlyList<MightPulseResource> HomeResources(int kid, string? tag)
    {
        var list = new List<MightPulseResource> { new KingdomResource(kid) };
        if (!string.IsNullOrEmpty(tag))
            list.Add(new AllianceResource(kid, tag));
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
                try
                {
                    await RunOnceAsync(time.GetUtcNow(), stoppingToken).ConfigureAwait(false);
                }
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
        using var activity = Diagnostics.Telemetry.StartRoot("HomeRefreshJob tick");
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return; // another node runs the jobs
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        await PruneAsync(now, s, ct).ConfigureAwait(false);

        if (s.HomeKingdomId is not { } kid)
            return;
        var data = TimeSpan.FromMinutes(s.HomeDataRefreshMinutes);
        foreach (var r in HomeResources(kid, s.HomeAllianceTag))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var every = r is KvkScoresResource ? await ScoresEveryAsync(r, now, s, ct).ConfigureAwait(false) : data;
                if (every is null || !await IsDueAsync(r, now, every.Value, ct).ConfigureAwait(false))
                    continue;
                if (
                    callLog is not null
                    && await callLog.CallsTodayAsync(ApiCallSource.Background, ct).ConfigureAwait(false) >= s.BackgroundMaxCallsPerDay
                )
                {
                    logger?.LogInformation(
                        "The background daily budget ({Budget}) is used up; the home job waits for tomorrow",
                        s.BackgroundMaxCallsPerDay
                    );
                    return;
                }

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

    /// <summary>How often to ask for KvK scores now: the in-KvK interval while a battle day runs, the idle one otherwise (null: not at all).</summary>
    private async Task<TimeSpan?> ScoresEveryAsync(MightPulseResource r, DateTimeOffset now, SiteSettings s, CancellationToken ct)
    {
        var copy = await store.GetAsync(r.Key, ct).ConfigureAwait(false);
        KvkScoresDto? scores = null;
        if (copy is not null)
        {
            try
            {
                scores = JsonSerializer.Deserialize<KvkScoresDto>(copy.Json, MightPulseJson.Options);
            }
            catch (JsonException) { }
        }

        if (KvkRunning(scores, now, TimeSpan.FromMinutes(Math.Max(0, s.KvkGraceMinutes))))
            return TimeSpan.FromMinutes(s.HomeScoresRefreshMinutes);
        return s.HomeScoresIdleMinutes > 0 ? TimeSpan.FromMinutes(s.HomeScoresIdleMinutes) : null;
    }

    /// <summary>Whether a battle day of <paramref name="scores"/> covers <paramref name="now"/>, widened by <paramref name="grace"/> on both sides.</summary>
    public static bool KvkRunning(KvkScoresDto? scores, DateTimeOffset now, TimeSpan grace)
    {
        foreach (var day in scores?.Days ?? [])
        {
            if (day.BeginTs is not { } b || day.EndTs is not { } e)
                continue;
            var begin = DateTimeOffset.FromUnixTimeSeconds(b) - grace;
            var end = DateTimeOffset.FromUnixTimeSeconds(e) + grace;
            if (now >= begin && now <= end)
                return true;
        }

        return false;
    }

    private async Task<bool> IsDueAsync(MightPulseResource r, DateTimeOffset now, TimeSpan every, CancellationToken ct)
    {
        var last = (await store.GetAsync(r.Key, ct).ConfigureAwait(false))?.FetchedUtc;
        if (_attempts.TryGetValue(r.Key, out var attempt) && (last is null || attempt > last))
            last = attempt;
        return last is null || now - last >= every;
    }

    private async Task PruneAsync(DateTimeOffset now, SiteSettings s, CancellationToken ct)
    {
        if (_lastPrune is { } last && now - last < PruneEvery)
            return;
        _lastPrune = now; // also when it fails: a failing prune retries tomorrow, not every minute
        if (s.RefreshLogRetentionDays <= 0)
            return; // 0 keeps the log forever
        try
        {
            await db.ExecuteAsync(
                    "DELETE FROM refresh_log WHERE requested_utc < @cutoff",
                    new { cutoff = (now - TimeSpan.FromDays(s.RefreshLogRetentionDays)).UtcDateTime },
                    ct
                )
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Pruning the refresh log failed");
        }
    }
}
