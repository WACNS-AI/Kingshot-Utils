using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>
/// "Load it now" (spec S7 section 7): one interactive read of another kingdom's game calendar, stored for everyone. Never runs on a page view.
/// The rules (switch, copy age, daily cap) are catalog settings; the cap is counted from <c>api_calls</c> rows of the source
/// <see cref="ApiCallSource.ScheduleFetch"/> for the current UTC day, so it survives restarts and holds on every node.
/// </summary>
public sealed class ScheduleFetchService(
    IMightPulseClient client,
    IMightPulseRefresher refresher,
    ApiCallLog callLog,
    ISettings settings,
    TimeProvider time,
    ILogger<ScheduleFetchService>? logger = null
)
{
    /// <summary>The decision before any call. Null means "go ahead". Pure, so the order of the rules has a unit test.</summary>
    public static ScheduleFetchOutcome? Decide(
        bool enabled, bool validKingdom, double? copyAgeMinutes, int minAgeMinutes, int callsToday, int maxPerDay, int userCallsToday = 0, int maxPerUserPerDay = int.MaxValue)
    {
        if (!enabled)
            return ScheduleFetchOutcome.Disabled;
        if (!validKingdom)
            return ScheduleFetchOutcome.InvalidKingdom;
        if (copyAgeMinutes is { } age && age < minAgeMinutes)
            return ScheduleFetchOutcome.TooFresh;
        if (callsToday >= maxPerDay || userCallsToday >= maxPerUserPerDay)
            return ScheduleFetchOutcome.CapReached;
        return null;
    }

    // One fetch at a time: the freshness check, the daily cap and the claim of a call are read-then-act, so concurrent requests
    // must not all pass them. Loads are rare (signed-in, rate-limited, capped), so one lock is cheap.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateOnly _claimDay;
    private readonly Dictionary<long, int> _claimedByUser = [];

    public async Task<ScheduleFetchOutcome> FetchAsync(int? kid, long? userId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            return await FetchLockedAsync(kid, userId, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ScheduleFetchOutcome> FetchLockedAsync(int? kid, long? userId, CancellationToken ct)
    {
        var enabled = await settings.GetAsync(SchedulePageSettings.FetchEnabled, ct);
        var minAge = await settings.GetAsync(SchedulePageSettings.FetchMinAgeMinutes, ct);
        var cap = await settings.GetAsync(SchedulePageSettings.FetchMaxPerDay, ct);
        var perUser = await settings.GetAsync(SchedulePageSettings.FetchMaxPerUserPerDay, ct);

        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        if (_claimDay != today)
        {
            _claimDay = today;
            _claimedByUser.Clear();
        }

        double? ageMinutes = null;
        var calls = 0;
        if (enabled && kid is { } k)
        {
            // The stored copy only: asking for it never reaches the API.
            using (StoredOnly.Use())
            {
                var stored = await client.GetEventsAsync(k, CallPriority.Interactive, ct);
                if (stored is { IsOk: true, DataTime: { } at })
                    ageMinutes = (time.GetUtcNow() - at).TotalMinutes;
            }

            // The count includes calls still queued for the ledger, and the lock keeps the next fetch from reading before this one is queued.
            calls = await callLog.CallsTodayAsync([ApiCallSource.ScheduleFetch], ct);
        }

        var userCalls = userId is { } u && _claimedByUser.TryGetValue(u, out var n) ? n : 0;
        if (Decide(enabled, kid is not null, ageMinutes, minAge, calls, cap, userCalls, perUser) is { } refused)
            return refused;

        if (userId is { } claimer)
            _claimedByUser[claimer] = userCalls + 1;

        try
        {
            using var source = ApiCallSource.Use(ApiCallSource.ScheduleFetch);
            var read = await refresher.RefreshAsync(new EventsResource(kid!.Value), CallPriority.Interactive, userId, ct);
            return read.Status == MightPulseStatus.Ok ? ScheduleFetchOutcome.Loaded : ScheduleFetchOutcome.Unreachable;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Loading the game calendar of kingdom {Kid} failed", kid);
            return ScheduleFetchOutcome.Unreachable;
        }
    }
}

/// <summary>The planner's view of "Load it now" (spec S7 section 7): interactive reads of kind <c>events</c>, at most <c>schedule.fetch_max_per_day</c> a day.</summary>
public sealed class ScheduleFetchQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "schedule.other-kingdom-fetch";
    public string LabelKey => "Quota.Consumer.ScheduleFetch";
    public string EnabledSettingKey => SchedulePageSettings.FetchEnabled.Key;
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.ScheduleFetch];

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        // The cap is the ceiling; the plan assumes the owner's planned figure (schedule.fetch_plan_per_day) and never more than the cap.
        var perDay = Math.Min(ctx.Settings.Get(SchedulePageSettings.FetchMaxPerDay), ctx.Settings.Get(SchedulePageSettings.FetchPlanPerDay));
        return [new QuotaLine(QuotaKinds.Endpoint("events"), "", "Admin.Quota.Freq.WhenUserLoadsCalendar", perDay, CostClass.Charged, 1, false, "events")];
    }
}
