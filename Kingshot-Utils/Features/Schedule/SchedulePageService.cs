using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>What the controller hands the builder: the visitor's choices, already parsed.</summary>
public sealed record SchedulePageRequest(int? Kid, string? View, string? Kinds);

/// <summary>
/// Builds the schedule page (spec S7 section 6.1): one <see cref="IScheduleService"/> read, one batched sign-up summary read, one read of the
/// sign-up deadlines, and the owner's unmapped count. Makes no MightPulse call. A source that fails is caught by the schedule service, which
/// reports <c>Partial</c>; nothing here throws to the page.
/// </summary>
public sealed class SchedulePageService(
    IScheduleService schedule,
    ISignupsQuery signups,
    EventStore events,
    IMeAccessor meAccessor,
    IAccessService access,
    ISettings settings,
    ISiteSettingsService site,
    IScheduleMappingQueue mapping,
    Kingshot_Utils.Features.Accounts.HomeKingdomResolver homes,
    TimeProvider time
)
{
    public async Task<SchedulePageVm> BuildAsync(SchedulePageRequest request, CancellationToken ct)
    {
        var me = await meAccessor.GetAsync(ct);
        var siteSettings = await site.GetAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var zone = SchedulePageLogic.Zone(me.TimeZoneId, out var zoneFellBack);

        // The player's own home is read fresh (Me's per-user copy is not dropped when it changes), then Me's kingdom (the linked
        // governor's), then the site's home.
        var homeKid = (await homes.PersonalAsync(ct))?.Kid ?? me.Kingdom?.Kid ?? (siteSettings.HomeKingdomId is > 0 ? siteSettings.HomeKingdomId : null);
        var kid = request.Kid ?? homeKid;
        var view = SchedulePageLogic.ParseView(request.View, await settings.GetAsync(SchedulePageSettings.DefaultView, ct));

        // "Mine" needs a signed-in visitor and the schedule.personal feature; the sign-up buttons follow the events.signups feature.
        var mineAllowed = me.IsSignedIn && await access.CanAsync(ScheduleFeatures.Personal, ct);
        var signupsAllowed = await access.CanAsync(EventFeatures.Signups, ct);
        var chips = SchedulePageLogic.VisibleChips(await settings.GetAsync(SchedulePageSettings.KindChips, ct), mineAllowed);
        var selected = SchedulePageLogic.SelectedChips(request.Kinds, chips);

        var rules = new SchedulePageLogic.WindowRules(
            await settings.GetAsync(SchedulePageSettings.TodayMode, ct),
            await settings.GetAsync(SchedulePageSettings.WeekDays, ct),
            await settings.GetAsync(SchedulePageSettings.NowHorizonHours, ct),
            await settings.GetAsync(ScheduleSettings.WindowDaysMax, ct),
            siteSettings.GameDailyResetUtc
        );
        var period = SchedulePageLogic.Window(view, now, zone, rules);
        var limit = await settings.GetAsync(SchedulePageSettings.Limit, ct);

        // The chips filter after the schedule answers ("Mine" by sign-up and alliance), so with any chip chosen the schedule must not cut
        // first: the page filters, then cuts to schedule.page.limit. Otherwise a member's sign-ups after the first batch never show.
        var filtered = selected.Count > 0;
        var result = await schedule.GetAsync(
            new ScheduleQuery(
                period.FromUtc,
                period.ToUtc,
                SchedulePageLogic.QueryKinds(selected),
                kid,
                Limit: limit,
                IncludeEnded: true,
                Uncut: filtered
            ),
            ct
        );

        var myEventIds = selected.Contains(SchedulePageLogic.ChipMine) && mineAllowed
            ? await signups.MyEventIdsAsync(me, period.FromUtc, period.ToUtc, ct)
            : new HashSet<long>();
        var matched = result.Items.Where(i => SchedulePageLogic.Matches(i, selected, myEventIds, me.Alliance?.Aid)).ToList();
        // "Only the first N are shown": uncut, that is more matches than the limit; cut by the schedule, it is a full batch.
        var truncated = filtered ? matched.Count > limit : result.Items.Count >= limit;
        var items = matched.Take(limit).ToList();

        var eventIds = items.Where(i => i.EventId is not null).Select(i => i.EventId!.Value).Distinct().ToList();
        var summaries = signupsAllowed && eventIds.Count > 0
            ? await signups.SummariesAsync(eventIds, me, ct)
            : new Dictionary<long, SignupSummary>();
        var instances = !signupsAllowed || eventIds.Count == 0 ? new Dictionary<long, EventInstance>() : (await events.GetManyAsync(eventIds, ct)).ToDictionary(e => e.Id);

        var rows = items.Select(i => Row(i, summaries, instances, myEventIds, me.Alliance?.Aid)).ToList();

        var closingMinutes = await settings.GetAsync(SchedulePageSettings.ClosingSoonMinutes, ct);
        var live = new List<ScheduleRowVm>();
        var next = new List<ScheduleRowVm>();
        var closing = new List<ScheduleRowVm>();
        var today = new List<ScheduleRowVm>();
        var earlier = new List<ScheduleRowVm>();
        IReadOnlyList<ScheduleDayVm> days = [];

        switch (view)
        {
            case ScheduleView.Today:
                foreach (var row in rows)
                    (SchedulePageLogic.IsEnded(row.Item, now) ? earlier : today).Add(row);
                break;
            case ScheduleView.Week:
                days = SchedulePageLogic.GroupByDay(rows.Where(r => !SchedulePageLogic.IsEnded(r.Item, now)), zone, SchedulePageLogic.LocalDay(now, zone));
                break;
            default:
                var nextCount = await settings.GetAsync(SchedulePageSettings.NowNextCount, ct);
                var active = rows.Where(r => r.Item.State is ScheduleState.Live or ScheduleState.Upcoming).ToList();
                live.AddRange(active.Where(r => r.Item.State == ScheduleState.Live));
                closing.AddRange(active.Where(r => SchedulePageLogic.ClosesWithin(r.ClosesUtc, now, closingMinutes)));
                // A sign-up that is closing soon sits under "Closing soon" only, so "Next up" shows other things.
                next.AddRange(active.Where(r => r.Item.State == ScheduleState.Upcoming && !closing.Contains(r)).Take(nextCount));
                break;
        }

        var apiAsked = result.SourceAges.ContainsKey(ScheduleKind.ApiEvent);
        DateTimeOffset? apiTime = apiAsked ? result.SourceAges[ScheduleKind.ApiEvent] : null;
        var apiMissing = apiAsked && kid is not null && apiTime is null;
        var staleHours = await settings.GetAsync(SchedulePageSettings.StaleWarnHours, ct);
        var apiStale = apiTime is { } at && now - at.UtcDateTime > TimeSpan.FromHours(staleHours);

        var fetchEnabled = await settings.GetAsync(SchedulePageSettings.FetchEnabled, ct);
        var minAge = await settings.GetAsync(SchedulePageSettings.FetchMinAgeMinutes, ct);
        var canFetch = fetchEnabled && kid is not null && me.IsSignedIn && apiAsked && (apiMissing || now - apiTime!.Value.UtcDateTime >= TimeSpan.FromMinutes(minAge));

        int? unmapped = null;
        if (me.Visitor == MeVisitor.Owner && await settings.GetAsync(SchedulePageSettings.ShowMappingHint, ct))
        {
            var count = await mapping.CountUnmappedAsync(ct);
            if (count > 0)
                unmapped = count;
        }

        return new SchedulePageVm(
            view,
            kid,
            kid is not null && kid == homeKid,
            zone.Id,
            zoneFellBack,
            now,
            period,
            live,
            next,
            closing,
            today,
            days,
            earlier,
            ChipVms(chips, selected, kid, view),
            apiTime,
            apiMissing,
            apiStale,
            result.Partial && !apiMissing,
            truncated,
            limit,
            canFetch,
            unmapped,
            await settings.GetAsync(SchedulePageSettings.ShowUtc, ct),
            await settings.GetAsync(SchedulePageSettings.RefreshSeconds, ct),
            me.IsSignedIn
        );
    }

    private static ScheduleRowVm Row(
        ScheduleItem item,
        IReadOnlyDictionary<long, SignupSummary> summaries,
        IReadOnlyDictionary<long, EventInstance> instances,
        IReadOnlySet<long> myEventIds,
        long? myAid
    )
    {
        SignupSummary? summary = item.EventId is { } id && summaries.TryGetValue(id, out var s) ? s : null;
        var button = SchedulePageLogic.Button(item, summary);
        DateTime? closes = button.Kind is SignupButtonKind.Open or SignupButtonKind.JoinWaitlist && item.EventId is { } eid && instances.TryGetValue(eid, out var ev)
            ? DateTime.SpecifyKind(ev.DeadlineUtc, DateTimeKind.Utc)
            : null;
        var mine = (item.EventId is { } mid && myEventIds.Contains(mid)) || summary?.Mine is not null || (myAid is { } aid && item.Aid == aid);
        return new ScheduleRowVm(item, button, summary?.InCount ?? 0, summary?.WaitCount ?? 0, summary?.Cap, closes, mine);
    }

    private static IReadOnlyList<ScheduleChipVm> ChipVms(IReadOnlyList<string> visible, IReadOnlySet<string> selected, int? kid, ScheduleView view) =>
        visible
            .Select(token =>
            {
                var active = token == SchedulePageLogic.ChipAll ? selected.Count == 0 : selected.Contains(token);
                var kinds = token == SchedulePageLogic.ChipAll ? null : token;
                return new ScheduleChipVm(token, active, SchedulePageLogic.Url(kid, view, kinds));
            })
            .ToList();
}
