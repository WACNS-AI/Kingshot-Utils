using Kingshot_Utils.Settings;
using Kingshot_Utils.MightPulse.Keys;

namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Whether live data is running right now. <see cref="Reason"/> is a <see cref="SavedCopyPolicy"/> reason
/// (Paused, Busy or Limit), or null when live. <see cref="ResumesAt"/> is set only for Limit: the soonest any key's limit lifts.
/// </summary>
public sealed record DataSourceStatus(string? Reason, DateTimeOffset? ResumesAt)
{
    public static readonly DataSourceStatus Live = new(null, null);
}

/// <summary>
/// Reads the state behind the site-wide status line from what is already in memory (site settings, the key pool). It asks
/// <see cref="SourceHealth"/>, the same rule the saved-copy lines on data blocks use. Never throws: any failure counts as live.
/// </summary>
public sealed class DataSourceStatusService(ISiteSettingsService siteSettings, ApiKeyPool pool, TimeProvider time, ILogger<DataSourceStatusService> logger)
{
    public async Task<DataSourceStatus> GetAsync(CancellationToken ct = default)
    {
        try
        {
            var s = await siteSettings.GetAsync(ct).ConfigureAwait(false);
            await pool.EnsureLoadedAsync(ct).ConfigureAwait(false);
            var reason = SourceHealth.FallbackReason(s, pool.Snapshot(), pool.AnyAvailable(CallPriority.Interactive, s.InteractiveDailyReserve));
            if (reason is null)
                return DataSourceStatus.Live;
            DateTimeOffset? resumes = null;
            if (reason == SavedCopyPolicy.Limit)
            {
                var now = time.GetUtcNow();
                resumes = RetryTime.Earliest(pool.UsageLeases().Select(l => RetryTime.ForKey(l.Governor.BlockedUntil, l.Governor.Latest, now)));
            }
            return new DataSourceStatus(reason, resumes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Data source status unavailable; treating live data as running");
            return DataSourceStatus.Live;
        }
    }
}
