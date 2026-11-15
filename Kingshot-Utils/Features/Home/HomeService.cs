using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// The home dashboard for the configured kingdom and alliance. The four sections load in parallel and each keeps
/// its own status: a failing (or throwing) section becomes that section's problem, never the page's.
/// </summary>
public sealed class HomeService(
    SafeSiteSettings settings,
    AllianceService alliances,
    KingdomService kingdoms,
    KvkService kvk,
    EventsService events,
    TimeProvider time,
    ILogger<HomeService> logger,
    History.HistoryService? history = null
)
{
    public async Task<HomeVm> GetAsync(CancellationToken ct)
    {
        var site = await settings.GetAsync(ct);
        if (site.HomeKingdomId is not (> 0 and var kid))
            return HomeVm.NotConfigured;

        var tag = string.IsNullOrWhiteSpace(site.HomeAllianceTag) ? null : site.HomeAllianceTag.Trim();

        var allianceTask = tag is null
            ? Task.FromResult<PageResult<AllianceSummaryVm>?>(null)
            : Nullable(Guard("alliance", async () => Map(await alliances.GetAsync(kid, tag, ct), Summarize)));
        var kingdomTask = Guard("kingdom", async () => Map(await kingdoms.GetAsync(kid, ct), Summarize));
        var kvkTask = Guard("kvk", () => kvk.GetAsync(kid, ct));
        var now = time.GetUtcNow();
        var eventsTask = Guard("events", async () => Map(await events.GetAsync(kid, ct), e => UpcomingEvents.Select(e, now)));

        await Task.WhenAll(allianceTask, kingdomTask, kvkTask, eventsTask);

        var alliance = await allianceTask;
        var kingdom = await kingdomTask;
        if (history is not null)
        {
            try
            {
                // The API has no alliance growth: it comes from the site's own history. The kingdom's comes from the API,
                // and from history only when the API has none.
                if (alliance?.Model is { } a)
                    alliance = alliance with { Model = a with { PowerGain7d = await history.AllianceChange7dAsync(a.Kid, a.Tag, a.Aid, ct) } };
                if (kingdom.Model is { PowerGain7d: null } k)
                    kingdom = kingdom with { Model = k with { PowerGain7d = await history.KingdomChange7dAsync(k.Kid, ct) } };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Home power gain from history failed");
            }
        }

        return new HomeVm(true, kid, tag, alliance, kingdom, await kvkTask, await eventsTask);
    }

    private static async Task<PageResult<T>?> Nullable<T>(Task<PageResult<T>> task) => await task;

    /// <summary>Runs one section; an unexpected exception is logged and shown as Unavailable for that section only.</summary>
    private async Task<PageResult<T>> Guard<T>(string section, Func<Task<PageResult<T>>> load)
    {
        try
        {
            return await load();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home section {Section} failed", section);
            return new PageResult<T>(MightPulseStatus.Unavailable, default, false, null, null);
        }
    }

    private static PageResult<TOut> Map<TIn, TOut>(PageResult<TIn> p, Func<TIn, TOut> map) =>
        new(p.Status, p.Model is { } m ? map(m) : default, p.IsStale, p.AgeSeconds, p.RetryAfter, p.ResourceKey, p.DataTime);

    private static AllianceSummaryVm Summarize(AllianceDetailsVm a)
    {
        var kills = a.Roster.Where(m => m.Kills is not null).Select(m => m.Kills!.Value).ToList();
        return new AllianceSummaryVm(
            a.Kid,
            a.Tag,
            a.Name,
            a.Power,
            a.PowerRank,
            kills.Count == 0 ? null : kills.Sum(),
            a.MemberCount,
            a.ColourIndex
        )
        {
            Aid = a.Aid,
        };
    }

    private static KingdomSummaryVm Summarize(KingdomDetailsVm k) => new(k.Kid, k.Name, k.Power, k.PowerRank, k.PlayerCount, k.PowerGain7d);
}
