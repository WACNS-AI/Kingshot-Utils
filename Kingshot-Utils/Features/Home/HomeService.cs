using Kingshot_Utils.Accounts;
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
    Accounts.HomeKingdomResolver homes,
    AllianceService alliances,
    KingdomService kingdoms,
    KvkService kvk,
    EventsService events,
    TimeProvider time,
    ILogger<HomeService> logger,
    History.HistoryService? history = null,
    Accounts.CurrentVisitor? visitor = null,
    Accounts.GovernorLinkStore? links = null,
    Players.PlayerService? players = null,
    GiftCodes.GiftCodeStore? giftCodes = null,
    GiftCodes.Redeem.GiftRedeemService? redeem = null
)
{
    public async Task<HomeVm> GetAsync(CancellationToken ct)
    {
        if (await homes.ResolveAsync(ct) is not { } home)
            return HomeVm.NotConfigured;

        var kid = home.Kid;
        var tag = home.Tag;

        var allianceTask = tag is null
            ? Task.FromResult<PageResult<AllianceSummaryVm>?>(null)
            : Nullable(Guard("alliance", async () => Map(await alliances.GetAsync(kid, tag, ct), Summarize)));
        var kingdomTask = Guard("kingdom", async () => Map(await kingdoms.GetAsync(kid, ct), Summarize));
        var kvkTask = Guard("kvk", () => kvk.GetAsync(kid, ct));
        var now = time.GetUtcNow();
        var eventsTask = Guard("events", async () => Map(await events.GetAsync(kid, ct), e => UpcomingEvents.Select(e, now)));
        var youTask = YouAsync(ct);

        await Task.WhenAll(allianceTask, kingdomTask, kvkTask, eventsTask, youTask);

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

        return new HomeVm(true, kid, tag, alliance, kingdom, await kvkTask, await eventsTask, home.Personal) { You = await youTask };
    }

    /// <summary>
    /// The signed-in player's own governor ("Your player"), or null when they have not linked one. The profile comes from
    /// the API (the same resource as their player page); the 7-day change from the site's history; the gift codes still to
    /// redeem from the site's own redeem results.
    /// </summary>
    private async Task<PageResult<YouVm>?> YouAsync(CancellationToken ct)
    {
        if (visitor?.UserId is not { } userId || links is null || players is null)
            return null;
        GovernorLink? link;
        try
        {
            link = await links.GetAsync(userId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home: reading the linked player failed");
            return null;
        }

        if (link is null)
            return null;

        var gid = link.GovernorId;
        var page = await Guard("you", async () => Map(await players.GetProfileAsync(gid, ct), p => YouVm.From(gid, p)));
        var you = page.Model ?? new YouVm(gid);
        try
        {
            if (history is not null && long.TryParse(gid, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var g))
                you = you with { PowerChange7d = (await history.WatchedPlayerAsync(g, page.Model?.Uid, ct)).Change7d };
            if (giftCodes is not null && redeem is not null)
            {
                var done = (await redeem.ResultsForAsync(gid, ct))
                    .Where(r => r.Status is "success" or "already")
                    .Select(r => r.CodeId)
                    .ToHashSet();
                you = you with { GiftCodesToRedeem = (await giftCodes.ActiveAsync(ct)).Count(c => !done.Contains(c.Id)) };
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home: the linked player's change or gift codes failed");
        }

        return page with { Model = you };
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
