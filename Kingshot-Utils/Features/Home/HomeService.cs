using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// The home dashboard for the configured kingdom and alliance. The sections load in parallel and each keeps its own
/// status: a failing (or throwing) section becomes that section's problem, never the page's. The War Room, the intel feed
/// and the gift card are optional sections: each is nothing when its service is not wired or it fails.
/// </summary>
[ListsPlayers(PrivacySurface.Profile)]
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
    GiftCodes.Redeem.GiftRedeemService? redeem = null,
    GameCalendarService? calendar = null,
    HomeFeedService? feed = null,
    HomeClaimService? claim = null,
    ISiteSettingsService? settings = null,
    IAccessService? access = null,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy? privacy = null,
    IEntryContext? entry = null,
    ISettings? catalog = null,
    Schedule.IScheduleService? schedule = null
)
{
    /// <param name="ct">Cancellation.</param>
    /// <param name="includeYou">False when the page draws "My player" from <see cref="IMyCommand"/> instead: the legacy "you" section (a live profile read) is then skipped.</param>
    /// <param name="welcomeOnly">True when the page is the Welcome (or set-up) mode: only the first-screen facts are built, whatever kingdom the visitor's device remembers.</param>
    public async Task<HomeVm> GetAsync(CancellationToken ct, bool includeYou = true, bool welcomeOnly = false)
    {
        if (welcomeOnly || await ResolveAsync(ct) is not { } home)
            return await WelcomeAsync(ct, includeYou);

        var kid = home.Kid;
        var tag = home.Tag;

        var allianceTask = tag is null
            ? Task.FromResult<PageResult<AllianceSummaryVm>?>(null)
            : Nullable(Guard("alliance", async () => Map(await alliances.GetAsync(kid, tag, ct), Summarize)));
        var kingdomTask = Guard("kingdom", async () => Map(await kingdoms.GetAsync(kid, ct), Summarize));
        var kvkTask = Guard("kvk", () => kvk.GetAsync(kid, ct));
        var now = time.GetUtcNow();
        var eventsTask = Guard(
            "events",
            async () =>
                Map(await events.GetAsync(kid, ct), e => UpcomingEvents.Select(e, now, catalog.ValueOf(HomeSettings.UpcomingEventsShown)))
        );
        var youTask = includeYou ? YouAsync(ct) : Task.FromResult<PageResult<YouVm>?>(null);
        var calendarTask = CalendarAsync(ct);
        var feedTask = feed is null
            ? Task.FromResult<IReadOnlyList<FeedItemVm>?>(null)
            : Optional(
                "feed",
                () => feed.GetAsync(new HomeChoice(home.Kid, home.Tag, home.Personal, home.Source == EntrySource.Remembered), ct)
            );
        var giftTask = GiftAsync(ct);
        var siteTask = settings is null ? Task.FromResult<SiteSettings?>(null) : Optional("settings", () => settings.GetAsync(ct));

        await Task.WhenAll(allianceTask, kingdomTask, kvkTask, eventsTask, youTask, calendarTask, feedTask, giftTask, siteTask);

        var alliance = await allianceTask;
        var kingdom = await kingdomTask;
        if (history is not null)
        {
            try
            {
                // The API has no alliance growth: it comes from the site's own history. The kingdom's comes from the API,
                // and from history only when the API has none.
                if (alliance?.Model is { } a)
                    alliance = alliance with
                    {
                        Model = a with { PowerGain7d = await history.AllianceChange7dAsync(a.Kid, a.Tag, a.Aid, ct) },
                    };
                if (kingdom.Model is { PowerGain7d: null } k)
                    kingdom = kingdom with { Model = k with { PowerGain7d = await history.KingdomChange7dAsync(k.Kid, ct) } };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Home power gain from history failed");
            }
        }

        var you = await youTask;
        var (calendarVisible, calendarVm) = await calendarTask;
        var site = await siteTask;
        var gift = await giftTask;
        if (gift is not null)
            gift = gift with
            {
                GovernorName = you?.Model?.Name,
                ToRedeem = gift.Case == ClaimCase.Ready ? you?.Model?.GiftCodesToRedeem : null,
            };

        var kvkResult = await kvkTask;
        var page = new HomeVm(true, kid, tag, alliance, kingdom, kvkResult, await eventsTask, home.Personal)
        {
            Source = home.Source,
            You = you,
            Feed = await feedTask ?? [],
            Gift = gift,
            CalendarVisible = calendarVisible,
            KvkLiveSeconds = catalog.ValueOf(KvkSettings.LiveRefreshSeconds),
        };

        // Tile 2 needs the schedule; without it (failed) the War Room still counts down to the daily reset.
        var nextReset = calendarVm?.NextResetUtc ?? GameCalendarService.NextReset(now.UtcDateTime, site?.GameDailyResetUtc);
        var upcoming = await Optional("schedule", () => UpcomingAsync(kid, calendarVisible, now.UtcDateTime, ct)) ?? [];
        return page with
        {
            WarRoom = WarRoomBuilder.Build(kid, kvkResult?.Model, upcoming, nextReset, now.UtcDateTime, WarRoomOptions.From(catalog)),
        };
    }

    /// <summary>
    /// The kingdom this visit opens on: the player's own, the one this device viewed last, or the site's (<see cref="IEntryContext"/>).
    /// A remembered kingdom or alliance the visitor may not open is already dropped by the entry context.
    /// </summary>
    private async Task<(int Kid, string? Tag, bool Personal, EntrySource Source)?> ResolveAsync(CancellationToken ct)
    {
        if (entry is null)
            return await homes.ResolveAsync(ct) is { } h
                ? (h.Kid, h.Tag, h.Personal, h.Personal ? EntrySource.Personal : EntrySource.Site)
                : null;

        if (await entry.KingdomAsync(ct) is not { } k)
            return null;
        // The entry context already drops a remembered kingdom or alliance this visitor may not open.
        var alliance = await entry.AllianceAsync(ct);
        return (k.Kid, alliance is { } a && a.Kid == k.Kid ? a.Tag : null, k.Source == EntrySource.Personal, k.Source);
    }

    /// <summary>
    /// The first screen when no kingdom is known (the site is not set up and this device has not viewed one): up to
    /// <see cref="SiteSettings.WelcomeCodesShown"/> active gift codes when the list is visible, the daily reset and the next scheduled event.
    /// Nothing here calls the game API. A section that fails is left out.
    /// </summary>
    private async Task<HomeVm> WelcomeAsync(CancellationToken ct, bool includeYou)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var site = settings is null ? null : await Optional("settings", () => settings.GetAsync(ct));
        var nextReset = GameCalendarService.NextReset(now, site?.GameDailyResetUtc);

        IReadOnlyList<string> codes = [];
        long active = 0;
        var shown = Math.Clamp(
            site?.WelcomeCodesShown ?? new SiteSettings().WelcomeCodesShown,
            SiteSettings.MinWelcomeCodesShown,
            SiteSettings.MaxWelcomeCodesShown
        );
        if (
            giftCodes is not null
            && access is not null
            && shown > 0
            && await Optional("gift access", () => access.CanAsync(GiftCodeFeatures.List, ct))
        )
        {
            var head = await Optional("welcome codes", () => giftCodes.ActiveHeadAsync(shown, ct));
            if (head.Newest is { } newest)
            {
                codes = newest.Select(c => c.Code).ToList();
                active = head.Total;
            }
        }

        var (calendarVisible, calendarVm) = await CalendarAsync(ct);
        var next = calendarVm?.Items.FirstOrDefault(i => i.EndsUtc > now);
        var welcome = new WelcomeVm(codes, active, calendarVm?.NextResetUtc ?? nextReset, next?.Name, next?.StartsUtc);
        return HomeVm.NotConfigured with
        {
            You = includeYou ? await YouAsync(ct) : null,
            Welcome = welcome,
            CalendarVisible = calendarVisible,
        };
    }

    /// <summary>
    /// The coming events the War Room counts down to, from the merged schedule: the game's own calendar for the home kingdom, and the owner's events
    /// when the visitor may see the game calendar.
    /// </summary>
    private async Task<IReadOnlyList<Schedule.ScheduleItem>> UpcomingAsync(int kid, bool ownerEvents, DateTime nowUtc, CancellationToken ct)
    {
        if (schedule is null)
            return [];
        HashSet<Schedule.ScheduleKind> kinds = ownerEvents
            ? [Schedule.ScheduleKind.ApiEvent, Schedule.ScheduleKind.OwnerEvent]
            : [Schedule.ScheduleKind.ApiEvent];
        // The owner's events keep their own window (the calendar days setting); the game's calendar reaches as far as the schedule allows.
        var ownerDays = Math.Max(1, (await (settings?.GetAsync(ct) ?? Task.FromResult<SiteSettings?>(null)))?.EventCalendarDays ?? 7);
        var ownerUntil = nowUtc.AddDays(ownerDays);
        var result = await schedule.GetAsync(new Schedule.ScheduleQuery(nowUtc, nowUtc.AddDays(ownerDays + 3650), kinds, kid), ct);
        return result.Items.Where(i => i.Kind != Schedule.ScheduleKind.OwnerEvent || i.StartsUtc < ownerUntil).ToList();
    }

    /// <summary>The game calendar, when the visitor may see it: (visible, the calendar or null when it failed).</summary>
    private async Task<(bool Visible, GameCalendarVm? Vm)> CalendarAsync(CancellationToken ct)
    {
        if (calendar is null || access is null)
            return (false, null);
        var visible = await Optional("calendar access", () => access.CanAsync(EventFeatures.Calendar, ct));
        if (!visible)
            return (false, null);
        return (true, await Optional("calendar", () => calendar.GetAsync(CultureInfo.CurrentUICulture, ct)));
    }

    /// <summary>
    /// The gift card, or null when the gift code list is hidden or the section failed. The "you" fields are filled in
    /// once the "you" section has loaded.
    /// </summary>
    private async Task<GiftCardVm?> GiftAsync(CancellationToken ct)
    {
        if (giftCodes is null || claim is null || settings is null || access is null)
            return null;
        if (!(await Optional("gift access", () => access.CanAsync(GiftCodeFeatures.List, ct))))
            return null;

        return await Optional(
            "gift",
            async () =>
            {
                var (total, newest) = await giftCodes.ActiveHeadAsync(1, ct);
                var eligibility = await claim.EligibilityAsync(visitor?.UserId, ct);
                var site = await settings.GetAsync(ct);
                var cap = Math.Max(0, site.HomeClaimMaxCodes);
                var run = await claim.RecentRunAsync(visitor?.UserId, time.GetUtcNow(), ct);
                return new GiftCardVm(total, newest is [{ } first, ..] ? first.Code : null, eligibility.Case, null, null, cap)
                {
                    Run = run,
                    PollSeconds = site.ClaimPollSeconds,
                };
            }
        );
    }

    /// <summary>Runs one optional section: its value, or null when it throws (logged). Cancellation still propagates.</summary>
    private async Task<T?> Optional<T>(string section, Func<Task<T>> load)
    {
        try
        {
            return await load();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home section {Section} failed", section);
            return default;
        }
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
        if (privacy is not null && await privacy.IsOptedOutAsync(gid, gid, ct))
            return null;

        var page = await Guard(
            "you",
            async () =>
                Map(await players.GetProfileAsync(gid, ct), p => YouVm.From(gid, p, catalog.ValueOf(KingdomSettings.PowerBoardSlug)))
        );
        var you = page.Model ?? new YouVm(gid);
        try
        {
            if (
                history is not null
                && long.TryParse(gid, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var g)
            )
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

        return page with
        {
            Model = you,
        };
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
        new(p.Status, p.Model is { } m ? map(m) : default, p.IsStale, p.AgeSeconds, p.RetryAfter, p.ResourceKey, p.DataTime, p.ErrorCode);

    private AllianceSummaryVm Summarize(AllianceDetailsVm a)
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
            MemberCap = catalog.ValueOf(HomeSettings.AllianceMemberCap),
        };
    }

    private static KingdomSummaryVm Summarize(KingdomDetailsVm k) => new(k.Kid, k.Name, k.Power, k.PowerRank, k.PlayerCount, k.PowerGain7d);
}
