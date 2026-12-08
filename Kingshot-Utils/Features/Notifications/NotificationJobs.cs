using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Notifications.Handlers;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>
/// The shape of a notifier job: wait the owner's tick, then (on the node holding the job lock, and when the job's switch is on) do one pass.
/// A failing pass is logged and the loop carries on; no job ever pauses itself. Each reports into <c>job_status</c> under its own name.
/// </summary>
public abstract class NotifyJob(ISettings settings, TimeProvider time, IJobLeadership? leadership, JobStatus? jobStatus, ILogger logger) : BackgroundService
{
    public abstract string Name { get; }

    protected abstract SettingKey<bool> EnabledKey { get; }

    /// <summary>The wait between passes, from the settings snapshot (never blocks; the default applies until the first load).</summary>
    protected abstract TimeSpan Interval { get; }

    protected abstract Task<long> PassAsync(CancellationToken ct);

    protected ISettings Settings => settings;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => LoopAsync(stoppingToken));

    private async Task LoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, time, stop).ConfigureAwait(false);
                if (stop.IsCancellationRequested)
                    break;
                await RunOnceAsync(stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "The {Job} job failed; it will run again at the next tick", Name);
                if (jobStatus is not null)
                    await jobStatus.FailedAsync(Name, ex, time.GetUtcNow() + Interval, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>One wake-up: returns the number of things the pass handled (0 when this node is not the leader or the job is off).</summary>
    public async Task<long> RunOnceAsync(CancellationToken ct)
    {
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return 0;
        if (!await settings.GetAsync(EnabledKey, ct).ConfigureAwait(false))
        {
            if (jobStatus is not null)
                await jobStatus.SetOffUnlessPausedAsync(Name, ct).ConfigureAwait(false);
            return 0;
        }

        var handled = await PassAsync(ct).ConfigureAwait(false);
        if (jobStatus is not null)
            await jobStatus.SucceededAsync(Name, time.GetUtcNow() + Interval, null, ct).ConfigureAwait(false);
        return handled;
    }
}

/// <summary>Turns pending messages into delivery rows, and once a minute re-publishes "new code" messages that a restart lost.</summary>
public sealed class NotificationFanoutJob(
    NotificationFanout fanout,
    GiftCodeReconciler reconciler,
    ISettings settings,
    TimeProvider time,
    ILogger<NotificationFanoutJob> logger,
    IJobLeadership? leadership = null,
    JobStatus? jobStatus = null
) : NotifyJob(settings, time, leadership, jobStatus, logger)
{
    public static readonly TimeSpan SweepEvery = TimeSpan.FromMinutes(1);
    private DateTimeOffset _lastSweep = DateTimeOffset.MinValue;

    public override string Name => "notify-fanout";

    protected override SettingKey<bool> EnabledKey => NotifySettings.FanoutJobEnabled;

    protected override TimeSpan Interval => TimeSpan.FromSeconds(Settings.Current(NotifySettings.FanoutTickSeconds));

    protected override async Task<long> PassAsync(CancellationToken ct)
    {
        long handled = 0;
        if (time.GetUtcNow() - _lastSweep >= SweepEvery)
        {
            _lastSweep = time.GetUtcNow();
            try
            {
                handled += await reconciler.RunOnceAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "The gift-code reconcile sweep failed");
            }
        }

        return handled + await fanout.RunOnceAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>Sends the deliveries that are due.</summary>
public sealed class NotificationDeliveryJob(
    NotificationDelivery delivery,
    ISettings settings,
    TimeProvider time,
    ILogger<NotificationDeliveryJob> logger,
    IJobLeadership? leadership = null,
    JobStatus? jobStatus = null
) : NotifyJob(settings, time, leadership, jobStatus, logger)
{
    public override string Name => "notify-delivery";

    protected override SettingKey<bool> EnabledKey => NotifySettings.DeliveryJobEnabled;

    protected override TimeSpan Interval => TimeSpan.FromSeconds(Settings.Current(NotifySettings.DeliveryTickSeconds));

    protected override async Task<long> PassAsync(CancellationToken ct) => await delivery.RunOnceAsync(ct).ConfigureAwait(false);
}

/// <summary>Deletes what has outlived its retention, in batches (<c>notify.retention.batch_size</c>).</summary>
public sealed class NotificationRetentionJob(
    NotificationStore store,
    ISettings settings,
    TimeProvider time,
    ILogger<NotificationRetentionJob> logger,
    IJobLeadership? leadership = null,
    JobStatus? jobStatus = null
) : NotifyJob(settings, time, leadership, jobStatus, logger)
{
    /// <summary>A pass stops after this many batches per kind, so one tick cannot hold the database for long; the next tick carries on.</summary>
    public const int MaxBatchesPerKind = 50;

    private readonly TimeProvider _time = time;

    public override string Name => "notify-retention";

    protected override SettingKey<bool> EnabledKey => NotifySettings.RetentionJobEnabled;

    protected override TimeSpan Interval => TimeSpan.FromMinutes(Settings.Current(NotifySettings.RetentionTickMinutes));

    protected override async Task<long> PassAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var batch = await Settings.GetAsync(NotifySettings.RetentionBatchSize, ct).ConfigureAwait(false);
        var inboxDays = await Settings.GetAsync(NotifySettings.InboxRetentionDays, ct).ConfigureAwait(false);
        var logDays = await Settings.GetAsync(NotifySettings.LogRetentionDays, ct).ConfigureAwait(false);
        long removed = 0;
        removed += await LoopAsync(n => store.DeleteInboxAsync(now.AddDays(-inboxDays), batch, ct), batch);
        removed += await LoopAsync(n => store.DeleteLogAsync(now.AddDays(-logDays), batch, ct), batch);
        // A message is kept as long as the longest-lived delivery could be, so its dedupe key outlives every row that refers to it.
        removed += await LoopAsync(n => store.DeleteOrphanMessagesAsync(now.AddDays(-Math.Max(inboxDays, logDays)), batch, ct), batch);
        return removed;
    }

    private static async Task<long> LoopAsync(Func<int, Task<int>> deleteBatch, int batch)
    {
        long total = 0;
        for (var i = 0; i < MaxBatchesPerKind; i++)
        {
            var n = await deleteBatch(i).ConfigureAwait(false);
            total += n;
            if (n < batch)
                break;
        }

        return total;
    }
}
