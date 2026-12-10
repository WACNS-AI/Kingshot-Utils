using Kingshot_Utils.Features.Events;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>
/// The pure rules of the schedule page (spec S7 section 6.1): the windows of the three views, day boundaries in the viewer's zone (DST
/// aware), the chips, the sign-up button table and the grouping. No I/O, so every rule has a plain unit test.
/// </summary>
public static class SchedulePageLogic
{
    public const string ChipAll = "all";
    public const string ChipMine = "mine";

    public static ScheduleView ParseView(string? value, string? fallback) =>
        ViewOf(value) ?? ViewOf(fallback) ?? ScheduleView.Now;

    private static ScheduleView? ViewOf(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "now" => ScheduleView.Now,
            "today" => ScheduleView.Today,
            "week" => ScheduleView.Week,
            _ => null,
        };

    public static string ViewToken(ScheduleView view) =>
        view switch
        {
            ScheduleView.Today => "today",
            ScheduleView.Week => "week",
            _ => "now",
        };

    /// <summary>The viewer's zone; an unknown id falls back to UTC and <paramref name="fellBack"/> says so (the page then writes "Times shown in UTC").</summary>
    public static TimeZoneInfo Zone(string? id, out bool fellBack)
    {
        fellBack = false;
        if (string.IsNullOrWhiteSpace(id) || string.Equals(id, "UTC", StringComparison.OrdinalIgnoreCase))
            return TimeZoneInfo.Utc;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            fellBack = true;
            return TimeZoneInfo.Utc;
        }
    }

    public static DateOnly LocalDay(DateTime utc, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));

    /// <summary>
    /// The UTC instant of local midnight at the start of <paramref name="day"/>. A midnight the zone skips (a spring-forward at 00:00) moves to the
    /// first valid time after it; an ambiguous one (a fall-back) uses the earlier instant: the same rule as the schedule's recurrences.
    /// </summary>
    public static DateTime DayStartUtc(DateOnly day, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(30);
        if (zone.IsAmbiguousTime(local))
        {
            var offset = zone.GetAmbiguousTimeOffsets(local).Max(); // the earlier instant has the larger offset
            return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
        }

        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(local, zone), DateTimeKind.Utc);
    }

    public sealed record WindowRules(
        string TodayMode,
        int WeekDays,
        int NowHorizonHours,
        int WindowDaysMax,
        string? ResetUtc
    );

    /// <summary>The span each view asks for. The Today span is the game day (last reset to next reset) or the viewer's local day, from <c>schedule.page.today_mode</c>.</summary>
    public static SchedulePeriod Window(ScheduleView view, DateTime nowUtc, TimeZoneInfo zone, WindowRules rules)
    {
        nowUtc = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
        var next = GameCalendarService.NextReset(nowUtc, rules.ResetUtc);
        var last = next.AddSeconds(-GameCalendarService.ResetPeriodSeconds);
        var today = LocalDay(nowUtc, zone);
        DateTime from;
        DateTime to;
        switch (view)
        {
            case ScheduleView.Today:
                if (string.Equals(rules.TodayMode, "local_day", StringComparison.Ordinal))
                {
                    from = DayStartUtc(today, zone);
                    to = DayStartUtc(today.AddDays(1), zone);
                }
                else
                {
                    from = last;
                    to = next;
                }

                break;
            case ScheduleView.Week:
                from = DayStartUtc(today, zone);
                to = DayStartUtc(today.AddDays(Math.Max(1, rules.WeekDays)), zone);
                break;
            default:
                from = nowUtc;
                to = nowUtc.AddHours(Math.Max(1, rules.NowHorizonHours));
                break;
        }

        var cap = from.AddDays(Math.Max(1, rules.WindowDaysMax));
        if (to > cap)
            to = cap;
        return new SchedulePeriod(from, to, last, next);
    }

    /// <summary>The chips the page shows: the configured tokens in order, unknown ones dropped, and "mine" only for a signed-in visitor.</summary>
    public static IReadOnlyList<string> VisibleChips(IEnumerable<string> configured, bool signedIn)
    {
        var shown = new List<string>();
        foreach (var raw in configured)
        {
            var token = raw.Trim().ToLowerInvariant();
            if (!SchedulePageSettings.ChipTokens.Contains(token) || shown.Contains(token))
                continue;
            if (token == ChipMine && !signedIn)
                continue;
            shown.Add(token);
        }

        if (shown.Count == 0)
            shown.Add(ChipAll);
        return shown;
    }

    /// <summary>
    /// The chips named in <c>kinds=</c> (comma separated), limited to the visible ones. Empty means "all": nothing named, "all" named, or none of the names known.
    /// </summary>
    public static IReadOnlySet<string> SelectedChips(string? kinds, IReadOnlyList<string> visible)
    {
        var chosen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in (kinds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = part.ToLowerInvariant();
            if (token != ChipAll && visible.Contains(token))
                chosen.Add(token);
        }

        return chosen;
    }

    /// <summary>The kinds to ask the schedule for; null (everything) when no chip narrows it or "mine" is chosen (it also covers alliance items of any kind).</summary>
    public static IReadOnlySet<ScheduleKind>? QueryKinds(IReadOnlySet<string> selected)
    {
        if (selected.Count == 0 || selected.Contains(ChipMine))
            return null;
        var kinds = new HashSet<ScheduleKind>();
        foreach (var chip in selected)
        {
            switch (chip)
            {
                case "kvk":
                    kinds.Add(ScheduleKind.KvkDay);
                    break;
                case "bear":
                    kinds.Add(ScheduleKind.BearHunt);
                    kinds.Add(ScheduleKind.OwnerEvent);
                    break;
                case "alliance":
                    kinds.Add(ScheduleKind.OwnerEvent);
                    break;
                case "kingdom":
                    kinds.Add(ScheduleKind.ApiEvent);
                    // A game-calendar event adopted by an owner event is merged by the schedule service only when both sources are read.
                    kinds.Add(ScheduleKind.OwnerEvent);
                    break;
            }
        }

        return kinds;
    }

    /// <summary>Whether an item passes the chosen chips (the union of them). "Mine" is the visitor's sign-ups and the home alliance's items.</summary>
    public static bool Matches(ScheduleItem item, IReadOnlySet<string> selected, IReadOnlySet<long> myEventIds, long? myAid)
    {
        if (selected.Count == 0)
            return true;
        foreach (var chip in selected)
        {
            var hit = chip switch
            {
                "kvk" => item.Kind == ScheduleKind.KvkDay,
                "bear" => item.Kind == ScheduleKind.BearHunt || (item.Kind == ScheduleKind.OwnerEvent && item.HuntId is not null),
                "alliance" => item.Kind == ScheduleKind.OwnerEvent && item.HuntId is null,
                "kingdom" => item.Kind == ScheduleKind.ApiEvent || item.AlsoFrom.Contains(ScheduleKind.ApiEvent),
                ChipMine => (item.EventId is { } id && myEventIds.Contains(id)) || (myAid is { } aid && item.Aid == aid),
                _ => false,
            };
            if (hit)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The sign-up button table (spec 4.1). <paramref name="summary"/> is null for an item without a stored event; the daily reset, KvK days and API
    /// events with no mapping have no sign-up. A cancelled item has none: it is struck through.
    /// </summary>
    public static SignupButtonVm Button(ScheduleItem item, SignupSummary? summary)
    {
        if (item.SignupCode is not { Length: > 0 } code || item.EventId is null || summary is null || item.State == ScheduleState.Cancelled)
            return SignupButtonVm.NoButton;
        var href = "/sign-ups/" + Uri.EscapeDataString(code);
        if (summary.Mine == SignupState.In)
            return new(SignupButtonKind.Joined, "Schedule.Signup.Joined", null, href);
        if (summary.Mine == SignupState.Waitlist)
            return new(SignupButtonKind.Waitlist, "Schedule.Signup.Waitlist", summary.MyWaitlistPosition, href);
        if (!summary.Open)
            return new(SignupButtonKind.Closed, "Schedule.Signup.Closed", null, null);
        if (summary.Cap is { } cap && summary.InCount >= cap)
            return summary.WaitlistAllowed
                ? new(SignupButtonKind.JoinWaitlist, "Schedule.Signup.JoinWaitlist", null, href)
                : new(SignupButtonKind.Full, "Schedule.Signup.Full", null, null);
        return new(SignupButtonKind.Open, "Schedule.Signup.Open", null, href);
    }

    /// <summary>The ended items (state or end time already behind now).</summary>
    public static bool IsEnded(ScheduleItem item, DateTime nowUtc) =>
        item.State == ScheduleState.Ended || (item.State != ScheduleState.Live && item.EndsUtc is { } end && end <= nowUtc);

    /// <summary>Live items first (start order), then the rest in start order; the schedule's own order is kept for ties.</summary>
    public static IReadOnlyList<T> StartOrder<T>(IEnumerable<T> rows, Func<T, ScheduleItem> item) =>
        rows.Select((row, index) => (row, index)).OrderBy(x => item(x.row).StartsUtc).ThenBy(x => x.index).Select(x => x.row).ToList();

    /// <summary>
    /// Groups rows under their day in the viewer's zone. An item that started before the first day (it is still live) sits under the first day.
    /// Only days that have rows are returned, in date order.
    /// </summary>
    public static IReadOnlyList<ScheduleDayVm> GroupByDay(IEnumerable<ScheduleRowVm> rows, TimeZoneInfo zone, DateOnly firstDay)
    {
        var map = new SortedDictionary<DateOnly, List<ScheduleRowVm>>();
        foreach (var row in rows)
        {
            var day = LocalDay(row.Item.StartsUtc, zone);
            if (day < firstDay)
                day = firstDay;
            if (!map.TryGetValue(day, out var list))
                map[day] = list = [];
            list.Add(row);
        }

        return map.Select(kv => new ScheduleDayVm(kv.Key, DayStartUtc(kv.Key, zone), kv.Key == firstDay, StartOrder(kv.Value, r => r.Item))).ToList();
    }

    /// <summary>The address of the page for a kingdom, view and chip choice (the chips, the tabs and the redirects after a button use it).</summary>
    public static string Url(int? kid, ScheduleView view, string? kinds, string path = "/schedule")
    {
        var parts = new List<string>();
        if (kid is { } k)
            parts.Add("kingdom=" + k.ToString(System.Globalization.CultureInfo.InvariantCulture));
        parts.Add("view=" + ViewToken(view));
        if (!string.IsNullOrWhiteSpace(kinds))
            parts.Add("kinds=" + Uri.EscapeDataString(kinds));
        return path + "?" + string.Join("&", parts);
    }

    /// <summary>True when the sign-up deadline is still ahead and within <paramref name="minutes"/> (the "Closing soon" test).</summary>
    public static bool ClosesWithin(DateTime? closesUtc, DateTime nowUtc, int minutes) =>
        closesUtc is { } c && c > nowUtc && c <= nowUtc.AddMinutes(minutes);
}
