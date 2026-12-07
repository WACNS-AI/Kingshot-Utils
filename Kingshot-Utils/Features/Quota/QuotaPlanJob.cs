using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Quota;

/// <summary>
/// Once a day, from 00:10 UTC (leader only), writes yesterday's row per consumer to <c>quota_plan_days</c>: the calls the plan expected for a
/// normal day and the calls and charged calls <c>api_calls</c> shows under the consumer's source tags (and the kinds of its lines, so two
/// consumers that share a tag are told apart). It only records: nothing is changed or paused. Rows older than <c>quota.plan_keep_days</c> are
/// deleted.
/// </summary>
public sealed class QuotaPlanJob(
    IQuotaPlanner planner,
    QuotaPlanStore store,
    ApiCallLog calls,
    ISettings settings,
    TimeProvider time,
    ILogger<QuotaPlanJob>? logger = null,
    IJobLeadership? leadership = null
) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan RunAt = TimeSpan.FromMinutes(10);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        JobLoop.RunAsync("quota-plan", Tick, time, logger, ct => RunOnceAsync(time.GetUtcNow(), ct), stoppingToken);

    internal async Task RunOnceAsync(DateTimeOffset now, CancellationToken ct)
    {
        var utc = now.UtcDateTime;
        if (utc.TimeOfDay < RunAt)
            return;
        if (leadership is not null && !await leadership.IsLeaderAsync(ct).ConfigureAwait(false))
            return;
        var yesterday = DateOnly.FromDateTime(utc).AddDays(-1);
        if (await store.HasDayAsync(yesterday, ct).ConfigureAwait(false))
            return;

        var plan = await planner.BuildAsync(null, ct).ConfigureAwait(false);
        var observed = await calls.ObservedAsync(yesterday, yesterday.AddDays(1), ct).ConfigureAwait(false);
        var rows = new List<QuotaPlanDay>();
        foreach (var c in plan.Consumers)
        {
            var kinds = c.Normal.Lines.Select(l => l.Line.CostKind).Distinct().ToHashSet(StringComparer.Ordinal);
            var mine = observed.Where(r => c.Consumer.SourceTags.Contains(r.Source) && (kinds.Count == 0 || kinds.Contains(r.Kind))).ToList();
            rows.Add(
                new QuotaPlanDay(
                    yesterday,
                    c.Consumer.FeatureKey,
                    c.Enabled ? c.Normal.Charged : 0,
                    (int)Math.Min(int.MaxValue, mine.Sum(r => r.Calls)),
                    (int)Math.Min(int.MaxValue, mine.Sum(r => r.Charged))
                )
            );
        }

        await store.SaveDayAsync(rows, ct).ConfigureAwait(false);

        var keep = await settings.GetAsync(QuotaSettings.PlanKeepDays, ct).ConfigureAwait(false);
        await store.PruneAsync(yesterday.AddDays(-keep), ct).ConfigureAwait(false);
        logger?.LogInformation("Recorded the quota plan for {Day}: {Consumers} consumers", yesterday, rows.Count);
    }
}
