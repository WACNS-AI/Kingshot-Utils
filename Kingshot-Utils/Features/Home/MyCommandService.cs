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
/// The legacy page (<see cref="HomeService"/>: War Room, feed, tool tiles, fold) is built first, unchanged, and is removed by S9-c.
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
    IMyTargets targets,
    IHomeVisits visits,
    IStringLocalizer<SharedResource> l,
    HomeService home,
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
        var kingdomKnown = await entry.KingdomAsync(ct) is not null;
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

        // The legacy page first, as it was (it may still read live data until S9-c); the new sections below never do.
        var page = await home.GetAsync(ct, includeYou: false, welcomeOnly: mode is HomeMode.Welcome or HomeMode.NotConfigured);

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
            mode is HomeMode.KingdomBriefing or HomeMode.FirstRun && page is { Configured: true, Kid: { } kid }
                ? await GuardAsync("kingdom briefing", () => KingdomAsync(kid, ct))
                : Section<KingdomBriefingVm>.Hidden;
        // The hero (S9-b): the cards come from the same stored data and the gift card just built, so nothing is read twice.
        var hero = mode == HomeMode.Command ? await TryAsync("briefing", () => briefing.BuildAsync(me, gift.Model, ct)) : null;
        var firstRun = mode == HomeMode.FirstRun ? await FirstRunAsync(request, ct) : null;

        var moved = mode == HomeMode.Command && me.Kingdom is { MovedSinceChosen: true, OwnKid: not null };
        // The claim run's poll interval is the owner's (ClaimPollSeconds), read here so the card never leans on the legacy page's gift model.
        var poll = page.Gift?.PollSeconds;
        if (gift.Model?.Run is not null && poll is null)
            poll = (await TryAsync("claim poll", async () => (object)(await siteSettings.GetAsync(ct)).ClaimPollSeconds)) as int?;
        return new MyCommandVm(mode, me, gate, player, gift, kingdom, firstRun, request.JustLinked, request.CheckLater, moved, page, hero)
        {
            Alerts = alerts,
            ClaimPollSeconds = Math.Clamp(poll ?? new SiteSettings().ClaimPollSeconds, SiteSettings.MinClaimPollSeconds, SiteSettings.MaxClaimPollSeconds),
        };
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
