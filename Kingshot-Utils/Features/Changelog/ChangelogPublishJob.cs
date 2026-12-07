using Kingshot_Utils.Data;
using Kingshot_Utils.Jobs;

namespace Kingshot_Utils.Features.Changelog;

/// <summary>
/// Once a minute, on the node that holds the job lock: raises <see cref="ChangelogEntryPublished"/> for every published entry whose
/// time has come and that was not announced yet (a scheduled entry). The claim in <see cref="ChangelogService.AnnounceDueAsync"/> is one
/// <c>UPDATE ... WHERE announced_utc IS NULL</c>, so an entry is announced once even with two nodes.
/// </summary>
public sealed class ChangelogPublishJob(ChangelogService changelog, TimeProvider time, ILogger<ChangelogPublishJob>? logger = null, IJobLeadership? leadership = null)
    : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        JobLoop.RunAsync("changelog-publish", Tick, time, logger, TickAsync, stoppingToken);

    /// <summary>One wake-up: returns how many entries were announced.</summary>
    internal async Task<int> TickAsync(CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return 0;
        return await changelog.AnnounceDueAsync(ct).ConfigureAwait(false);
    }
}
