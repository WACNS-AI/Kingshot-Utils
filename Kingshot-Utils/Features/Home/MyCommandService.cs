using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Intel.Targets;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Features.Search;
using Kingshot_Utils.GameData;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// Home's new frame (S9-a): picks the mode, then builds the sections that are new (My player, the gift card on the shared builder, the first run, the
/// signed-out kingdom briefing). Every section is independent: one that throws becomes <see cref="SectionState.Failed"/> and the page still renders.
/// The new sections read stored data and SQL only and run inside <see cref="StoredOnly"/>, so opening Home never causes a game-API call through them.
/// S9-c removed the War Room and the legacy page service: KvK now (stored scores) replaces the War Room's KvK split, the header strip (S7) carries the
/// reset countdown, and the schedule service is the one source of events. The Kingdom watch (S9-d) is the reduced feed.
/// </summary>
public sealed class MyCommandService(
    IMeAccessor meAccessor,
    IAccessService access,
    IEntryContext entry,
    ISettings settings,
    IInsightEngine insights,
    AdvisorAccountStore advisorAccounts,
    IGameData gameData,
    IGiftCardBuilder gifts,
    IScheduleService schedule,
    IUnifiedSearch search,
    KvkService kvk,
    HomeFeedService feed,
    GiftCodeStore giftCodes,
    IMyTargets targets,
    IHomeVisits visits,
    IStringLocalizer<SharedResource> l,
    BriefingService briefing,
    ISiteSettingsService siteSettings,
    TimeProvider time,
    ILogger<MyCommandService> logger
) : IMyCommand
{
    /// <summary>Claim all on Home posts here; a refused reason that only needs a verified player reads in Home's own words.</summary>
    public static readonly GiftCardOptions GiftOptions = new(
        "/home/claim",
        new Dictionary<EligibilityReason, string> { [EligibilityReason.NotVerified] = "Home.Gift.Reason.NotVerified" },
        "/"
    );

    public async Task<MyCommandVm> BuildAsync(HomeRequest request, CancellationToken ct)
    {
        var me = await meAccessor.GetAsync(ct);
        var gate = await access.GateAsync(MeFeatures.Dashboard, ct);
        var home = await entry.KingdomAsync(ct);
        var kingdomKnown = home is not null;
        var signedOutOn = await settings.GetAsync(HomeSettings.SignedOutEnabled, ct);
        var mode = HomeModePicker.Pick(
            new HomeModeInputs(
                me.IsSignedIn,
                me.Visitor == MeVisitor.Owner,
                gate is FeatureGate.Allowed or FeatureGate.NeedsLink,
                me.Governor is not null,
                kingdomKnown,
                signedOutOn
            )
        );

        // The frame (whose kingdom, the first screen's facts, the feed) is built before the stored-only scope: the feed may read its own tables.
        var welcomeMode = mode is HomeMode.Welcome or HomeMode.NotConfigured;
        var frame = welcomeMode || home is null ? await WelcomeFrameAsync(ct) : await FrameAsync(home, mode != HomeMode.Command, ct);

        // The visit marker is touched once per Home view of a signed-in member with a player, before the sections are built (S9 section 4.1, step 4).
        var previousVisit = mode == HomeMode.Command ? await TouchVisitAsync(me, ct) : null;

        using var stored = StoredOnly.Use();
        var player = mode == HomeMode.Command ? await GuardAsync("my player", () => PlayerAsync(me, ct)) : Section<MyPlayerVm>.Hidden;
        var alerts = mode == HomeMode.Command
            ? await GuardAsync("alerts from my targets", () => AlertsAsync(previousVisit, ct))
            : Section<HomeAlertsVm>.Hidden;
        var gift = mode is HomeMode.Command or HomeMode.FirstRun or HomeMode.KingdomBriefing
            ? await GuardAsync("gift card", () => GiftAsync(me, ct))
            : Section<GiftCodes.GiftCardVm>.Hidden;
        var kingdom =
            mode is HomeMode.KingdomBriefing or HomeMode.FirstRun && frame is { Configured: true, Kid: { } kid }
                ? await GuardAsync("kingdom briefing", () => KingdomAsync(kid, ct))
                : Section<KingdomBriefingVm>.Hidden;
        // The hero (S9-b): the cards come from the same stored data and the gift card just built, so nothing is read twice.
        var hero = mode == HomeMode.Command ? await TryAsync("briefing", () => briefing.BuildAsync(me, gift.Model, ct)) : null;
        var firstRun = mode == HomeMode.FirstRun ? await FirstRunAsync(request, ct) : null;

        // KvK now (S9-c): the stored matchup of my kingdom. Its live state is also what makes the page reload itself.
        var kvkNow = Section<KvkNowVm>.Hidden;
        int? retryAfter = null;
        if (mode == HomeMode.Command && me.Kingdom?.Kid is { } myKid)
        {
            var (section, retry) = await KvkNowAsync(myKid, ct);
            kvkNow = section;
            retryAfter = retry;
        }

        var moved = mode == HomeMode.Command && me.Kingdom is { MovedSinceChosen: true, OwnKid: not null };
        return new MyCommandVm(mode, me, gate, player, gift, kingdom, firstRun, request.JustLinked, request.CheckLater, moved, frame with { RetryAfterSeconds = retryAfter }, hero)
        {
            KvkNow = kvkNow,
            Alerts = alerts,
        };
    }

    // ---------------------------------------------------------------- frame --

    /// <summary>Whose kingdom this is (the entry context's answer), the Kingdom watch rows and the claim run's poll interval.</summary>
    private async Task<HomeFrameVm> FrameAsync(EntryKingdom home, bool withFeed, CancellationToken ct)
    {
        var alliance = await entry.AllianceAsync(ct);
        var tag = alliance is { } a && a.Kid == home.Kid ? a.Tag : null;
        var personal = home.Source == EntrySource.Personal;
        IReadOnlyList<FeedItemVm> rows = [];
        try
        {
            // A signed-in member's movers are their Alerts from my targets (S9-d), so only the Kingdom watch's visitors read the feed.
            if (withFeed)
                rows = await feed.GetAsync(new Accounts.HomeChoice(home.Kid, tag, personal, home.Source == EntrySource.Remembered), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home section {Section} failed", "feed");
        }

        var site = await TryAsync("site settings", () => siteSettings.GetAsync(ct));
        return new HomeFrameVm(true, home.Kid, tag, home.Source, personal)
        {
            Feed = rows,
            ClaimPollSeconds = Math.Clamp(site?.ClaimPollSeconds ?? 5, SiteSettings.MinClaimPollSeconds, SiteSettings.MaxClaimPollSeconds),
        };
    }

    /// <summary>
    /// The first screen when no kingdom is known: up to <see cref="SiteSettings.WelcomeCodesShown"/> active gift codes when the list is visible, the next
    /// daily reset and the next scheduled item. Nothing here calls the game API. A part that fails is left out.
    /// </summary>
    private async Task<HomeFrameVm> WelcomeFrameAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var site = await TryAsync("site settings", () => siteSettings.GetAsync(ct));
        IReadOnlyList<string> codes = [];
        long active = 0;
        var shown = Math.Clamp(site?.WelcomeCodesShown ?? new SiteSettings().WelcomeCodesShown, SiteSettings.MinWelcomeCodesShown, SiteSettings.MaxWelcomeCodesShown);
        if (shown > 0 && await access.CanAsync(GiftCodeFeatures.List, ct))
        {
            try
            {
                var head = await giftCodes.ActiveHeadAsync(shown, ct);
                codes = head.Newest.Select(c => c.Code).ToList();
                active = head.Total;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Home section {Section} failed", "welcome codes");
            }
        }

        var nextReset = GameCalendarService.NextReset(now.UtcDateTime, site?.GameDailyResetUtc);
        ComingUpVm? next = null;
        var items = await TryAsync(
            "welcome schedule",
            () => schedule.GetAsync(new ScheduleQuery(now.UtcDateTime, now.UtcDateTime.AddDays(30), null, null), ct)
        );
        if (items is not null)
        {
            if (items.Items.Where(i => i.Kind == ScheduleKind.DailyReset && i.StartsUtc > now.UtcDateTime).OrderBy(i => i.StartsUtc).FirstOrDefault() is { } reset)
                nextReset = reset.StartsUtc;
            // The owner's events and the game's calendar are shown to those who may see the calendar.
            if (await access.CanAsync(EventFeatures.Calendar, ct)
                && items.Items.Where(i => i.State == ScheduleState.Upcoming && i.Kind is not (ScheduleKind.DailyReset or ScheduleKind.KvkDay)).OrderBy(i => i.StartsUtc).FirstOrDefault() is { } item)
                next = new ComingUpVm(item.Title, item.TitleKey, item.TitleArgs, item.StartsUtc, false);
        }

        return HomeFrameVm.NotConfigured with
        {
            Welcome = new WelcomeVm(codes, active, nextReset, next),
        };
    }

    // ---------------------------------------------------------------- kvk now --

    /// <summary>The stored KvK copy of my kingdom for the card, and the seconds the page should reload after while a day is live (or the scores are being prepared).</summary>
    private async Task<(Section<KvkNowVm> Section, int? RetryAfter)> KvkNowAsync(int kid, CancellationToken ct)
    {
        try
        {
            var result = await kvk.GetAsync(kid, ct);
            var showAfter = await settings.GetAsync(HomeSettings.KvkShowDaysAfter, ct);
            var verdicts = await access.CanAsync(InsightFeatures.Verdicts, ct);
            var vm = KvkNowBuilder.Build(result, kid, time.GetUtcNow(), showAfter, verdicts);
            if (vm.State == KvkNowState.Hidden)
                return (Section<KvkNowVm>.Hidden, null);
            // Only a live day reloads the page (vm.Live, after a stale copy's past days are settled as ended); a finished season does not.
            var retry = vm is { State: KvkNowState.Scores, Live: true }
                ? KvkRefresh.Seconds(result, headToHeadShown: false, liveSeconds: await settings.GetAsync(KvkSettings.LiveRefreshSeconds, ct))
                : null;
            return (new Section<KvkNowVm>(vm.State == KvkNowState.Failed ? SectionState.Failed : SectionState.Ok, vm, vm.DataTime), retry);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home section {Section} failed", "kvk now");
            return (new Section<KvkNowVm>(SectionState.Failed, new KvkNowVm(KvkNowState.Failed, kid, null, false, true, null)), null);
        }
    }

    // ---------------------------------------------------------------- my player --

    private async Task<Section<MyPlayerVm>> PlayerAsync(MeContext me, CancellationToken ct)
    {
        var g = me.Governor!;
        var now = time.GetUtcNow();
        var advisor = g.OptedOut ? null : await AdvisorAsync(me.UserId, now, ct);
        PlayerInsight? insight = null;
        if (!g.OptedOut && g.Nickname is not null)
        {
            long? id = long.TryParse(g.GovernorId, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
            insight = await insights.PlayerAsync(new PlayerInsightRequest(g.Uid, id, g.Kid), ct);
        }

        var verdicts = await access.CanAsync(InsightFeatures.Verdicts, ct);
        var percentiles = await access.CanAsync(InsightFeatures.Percentiles, ct);
        var max = verdicts
            ? Math.Min(await settings.GetAsync(HomeSettings.MeMaxVerdicts, ct), await settings.GetAsync(InsightSettings.MaxVerdicts, ct))
            : 0;
        var ring = percentiles && await settings.GetAsync(HomeSettings.MeShowRing, ct);
        var options = new MyPlayerOptions(
            max,
            ring,
            await settings.GetAsync(InsightSettings.PercentileTopCutoff, ct),
            percentiles,
            await access.CanAsync(InsightFeatures.Projections, ct),
            await access.CanAsync(InsightFeatures.Anomalies, ct)
        );
        var vm = MyPlayerBuilder.Build(me, insight, options, advisor);
        return new Section<MyPlayerVm>(vm.Stale ? SectionState.Stale : SectionState.Ok, vm, g.DataTime);
    }

    private async Task<AdvisorStepVm?> AdvisorAsync(long? userId, DateTimeOffset now, CancellationToken ct)
    {
        if (
            userId is not { } uid
            || !await settings.GetAsync(HomeSettings.MeShowAdvisor, ct)
            || !await access.CanAsync(AdvisorFeatures.Use, ct)
        )
            return null;
        try
        {
            var json = await advisorAccounts.GetJsonAsync(uid, ct);
            var account = json is null ? null : JsonSerializer.Deserialize<AdvisorAccount>(json);
            if (account is null)
                return new AdvisorStepVm(null, null);
            var data = await AdvisorGameData.LoadAsync(gameData, await settings.GetAsync(GameDataSettings.KvkPrepDays, ct), ct);
            var plan = AdvisorPlan.Build(account, now, data);
            return new AdvisorStepVm(plan.NextAction, plan.FollowUp);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A saved account that no longer parses is the same as none: the card invites the user to start again.
            logger.LogWarning(ex, "Home: the saved Advisor account could not be read");
            return new AdvisorStepVm(null, null);
        }
    }

    // ---------------------------------------------------------------- alerts from my targets --

    /// <summary>A failure to record the visit is logged and the page shows no divider (S9 section 6.6).</summary>
    private async Task<DateTimeOffset?> TouchVisitAsync(MeContext me, CancellationToken ct)
    {
        if (me.UserId is not { } userId)
            return null;
        try
        {
            return await visits.TouchAsync(userId, time.GetUtcNow(), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home: the visit marker could not be recorded");
            return null;
        }
    }

    private async Task<Section<HomeAlertsVm>> AlertsAsync(DateTimeOffset? previousVisit, CancellationToken ct)
    {
        if (!await access.CanAsync(MyTargets.FeatureKey, ct))
            return Section<HomeAlertsVm>.Hidden;
        var now = time.GetUtcNow();
        var windowDays = await settings.GetAsync(HomeSettings.AlertsWindowDays, ct);
        // Read at most home.alerts.fetch_cap: enough to count what is new and to say "See all {n}", never an unbounded list.
        var fetchCap = await settings.GetAsync(HomeSettings.AlertsFetchCap, ct);
        var alerts = await targets.AlertsAsync(TargetAlertsSection.Since(now, windowDays), fetchCap, ct);
        var tracking = alerts.Count > 0 || (await targets.TopAsync(1, ct)).Count > 0;
        var vm = TargetAlertsSection.Build(
            l,
            alerts,
            await settings.GetAsync(TargetSettings.AlertRosterMaxPerDay, ct),
            previousVisit,
            now,
            await settings.GetAsync(HomeSettings.AlertsMaxRows, ct),
            windowDays,
            tracking,
            capped: alerts.Count >= fetchCap
        );
        return Section<HomeAlertsVm>.Ok(vm);
    }

    // ---------------------------------------------------------------- gift card --

    private async Task<Section<GiftCodes.GiftCardVm>> GiftAsync(MeContext me, CancellationToken ct)
    {
        if (!await access.CanAsync(GiftCodeFeatures.List, ct))
            return Section<GiftCodes.GiftCardVm>.Hidden;
        return Section<GiftCodes.GiftCardVm>.Ok(await gifts.BuildAsync(me, GiftOptions, ct));
    }

    // ---------------------------------------------------------------- kingdom briefing --

    private async Task<Section<KingdomBriefingVm>> KingdomAsync(int kid, CancellationToken ct)
    {
        var verdicts = new List<Verdict>();
        if (await access.CanAsync(InsightFeatures.Verdicts, ct))
        {
            var max = Math.Min(
                await settings.GetAsync(HomeSettings.SignedOutMaxVerdicts, ct),
                await settings.GetAsync(InsightSettings.MaxVerdicts, ct)
            );
            if (max > 0)
            {
                var all = (await insights.KingdomAsync(kid, ct)).Verdicts;
                verdicts.AddRange(
                    MyPlayerBuilder
                        .Gated(
                            all,
                            await access.CanAsync(InsightFeatures.Percentiles, ct),
                            await access.CanAsync(InsightFeatures.Projections, ct),
                            await access.CanAsync(InsightFeatures.Anomalies, ct)
                        )
                        .Take(max)
                );
            }
        }

        var comingUp = new List<ComingUpVm>();
        var show = await access.CanAsync(EventFeatures.Calendar, ct);
        if (show)
        {
            var now = time.GetUtcNow().UtcDateTime;
            var days = await settings.GetAsync(HomeSettings.SignedOutComingUpDays, ct);
            var take = await settings.GetAsync(HomeSettings.UpcomingEventsShown, ct);
            var result = await schedule.GetAsync(
                new ScheduleQuery(
                    now,
                    now.AddDays(days),
                    new HashSet<ScheduleKind> { ScheduleKind.ApiEvent, ScheduleKind.OwnerEvent },
                    kid,
                    Limit: take
                ),
                ct
            );
            comingUp.AddRange(
                result
                    .Items.Where(i => i.State is ScheduleState.Live or ScheduleState.Upcoming)
                    .OrderBy(i => i.StartsUtc)
                    .Take(take)
                    .Select(i => new ComingUpVm(i.Title, i.TitleKey, i.TitleArgs, i.StartsUtc, i.State == ScheduleState.Live))
            );
        }

        return Section<KingdomBriefingVm>.Ok(new KingdomBriefingVm(kid, verdicts, comingUp, show));
    }

    // ---------------------------------------------------------------- first run --

    private async Task<FirstRunVm> FirstRunAsync(HomeRequest request, CancellationToken ct)
    {
        var enabled = await settings.GetAsync(HomeSettings.FirstRunEnabled, ct);
        var flag = request.LinkFlag is "empty" or "notfound" or "held" or "pick" or "noname" or "invalid" ? request.LinkFlag : null;
        IReadOnlyList<NameMatchVm> matches = [];
        if (enabled && flag == "pick" && !string.IsNullOrWhiteSpace(request.LinkQuery))
        {
            matches = await TryAsync("first run matches", () => NameMatchesAsync(request.LinkQuery!, ct)) ?? [];
            if (matches.Count == 0)
                flag = "noname";
        }

        return new FirstRunVm(enabled, flag, request.LinkQuery, flag is "held" or "notfound" ? request.LinkId : null, matches);
    }

    /// <summary>Players from the stored search index (opted-out players never appear: the search guards that), at most <c>home.first_run.name_matches</c>.</summary>
    public async Task<IReadOnlyList<NameMatchVm>> NameMatchesAsync(string query, CancellationToken ct)
    {
        var take = await settings.GetAsync(HomeSettings.FirstRunNameMatches, ct);
        var result = await search.RunAsync(
            new SearchRequest(query.Trim(), SearchType.Players, SearchFilters.None, 1, SearchMode.Suggest),
            ct
        );
        return result
            .Groups.Where(g => g.Kind == SearchKinds.Players)
            .SelectMany(g => g.Hits)
            .Where(h => !h.Live && !string.IsNullOrEmpty(h.RefKey) && !string.IsNullOrEmpty(h.Href))
            .Take(take)
            .Select(h => new NameMatchVm(h.RefKey, h.Title, h.Tag, h.Meta))
            .ToList();
    }

    // ---------------------------------------------------------------- helpers --

    private async Task<Section<T>> GuardAsync<T>(string section, Func<Task<Section<T>>> build)
    {
        try
        {
            return await build();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home section {Section} failed", section);
            return Section<T>.Failed;
        }
    }

    private async Task<T?> TryAsync<T>(string section, Func<Task<T>> build)
        where T : class
    {
        try
        {
            return await build();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Home section {Section} failed", section);
            return null;
        }
    }
}
