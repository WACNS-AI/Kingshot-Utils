using System.Globalization;
using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Shell;

/// <summary>One event chip of the header strip. <see cref="Clock"/> is already in the visitor's zone.</summary>
public sealed record DayStripChipVm(string Title, string Clock, string Iso, bool Live);

/// <summary>
/// What the header strip draws for one request (spec S7 section 4.2). <see cref="Countdown"/> is null when the reset block is off.
/// <see cref="Chips"/> is empty when nothing is on today; <see cref="Extra"/> counts the items past <c>strip.max_items</c>, up to the probe.
/// <see cref="ShowToday"/> is false when there is no game calendar data to speak for (no kingdom, no kind asked, the read failed, or a
/// source failed and nothing came back): the strip then shows the reset block alone rather than claim "No events today".
/// </summary>
public sealed record DayStripVm(
    KCountdownVm? Countdown,
    bool ShowToday,
    string ResetUtcLabel,
    IReadOnlyList<DayStripChipVm> Chips,
    int Extra,
    string ScheduleUrl,
    int DismissHours
)
{
    /// <summary>The x button shows only when the owner allows dismissal (<c>strip.dismiss_hours</c> above 0).</summary>
    public bool Dismissible => DismissHours > 0;
}

/// <summary>The visitor-specific part of a strip request: the kingdom (null when neither the visitor's nor the site's is known), the culture and the zone.</summary>
public sealed record DayStripRequest(int? Kid, string Culture, TimeZoneInfo Zone);

/// <summary>
/// Builds the header strip (S7-b). Reads stored schedule data only, for the window from now to the next game reset, for the kingdom in the
/// request: no access check and no visitor id in the read, so the cached value is safe to share. The items are cached for
/// <c>strip.cache_seconds</c> per kingdom, culture and reset; the reset countdown and the clock text are made per request.
/// Never throws for a failed schedule read: the strip shows the reset block alone.
/// </summary>
public sealed class DayStripBuilder(
    IScheduleService schedule,
    ISettings settings,
    ISiteSettingsService site,
    IMemoryCache cache,
    TimeProvider time,
    IStringLocalizer<SharedResource> l,
    ILogger<DayStripBuilder> log
)
{
    /// <summary>The strip for one request, or null when there is nothing to show (no items and the reset block is off).</summary>
    public async Task<DayStripVm?> BuildAsync(DayStripRequest request, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var siteSettings = await site.GetAsync(ct);
        var next = GameCalendarService.NextReset(now, siteSettings.GameDailyResetUtc);
        var showReset = await settings.GetAsync(DayStripSettings.ShowReset, ct);
        var maxItems = await settings.GetAsync(DayStripSettings.MaxItems, ct);
        var kinds = await settings.GetAsync(DayStripSettings.IncludeKinds, ct);

        var found = request.Kid is { } kid
            ? await ItemsAsync(kid, request.Culture, now, next, kinds, maxItems + DayStripSettings.MoreProbe, ct)
            : null;
        var items = found ?? [];
        if (!showReset && items.Count == 0)
            return null;

        var chips = items
            .Take(maxItems)
            .Select(i => new DayStripChipVm(
                i.Title,
                SchedulePageDisplay.Clock(i.StartsUtc, request.Zone),
                SchedulePageDisplay.Iso(i.StartsUtc),
                i.State == ScheduleState.Live
            ))
            .ToList();
        var countdown = showReset
            ? new KCountdownVm(
                next,
                true,
                l["Strip.Reset"].Value,
                GameCalendarService.ResetPeriodSeconds,
                ReloadAtZero: false,
                ShowDays: false,
                // On every page: the minute line is read when the visitor reaches it, never announced on its own.
                Announce: false
            )
            : null;

        return new DayStripVm(
            countdown,
            found is not null,
            siteSettings.GameDailyResetUtc + " UTC",
            chips,
            Math.Max(0, items.Count - maxItems),
            SchedulePageLogic.Url(request.Kid, ScheduleView.Today, null),
            await settings.GetAsync(DayStripSettings.DismissHours, ct)
        );
    }

    /// <summary>
    /// True when the path is one of the prefixes or under one (segment boundary, case ignored): <c>/schedule</c> hides <c>/schedule/x</c>,
    /// not <c>/schedule-x</c>.
    /// </summary>
    public static bool IsHiddenPath(string? path, IEnumerable<string> prefixes)
    {
        var current = (path ?? "/").TrimEnd('/');
        foreach (var raw in prefixes)
        {
            var prefix = raw.Trim().TrimEnd('/');
            if (prefix.Length == 0)
                continue;
            if (
                string.Equals(current, prefix, StringComparison.OrdinalIgnoreCase)
                || current.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase)
            )
                return true;
        }
        return false;
    }

    private sealed record CachedItems(IReadOnlyList<ScheduleItem>? Items);

    /// <summary>Today's live and upcoming items, or null when there is no data to speak for (see <see cref="DayStripVm.ShowToday"/>).</summary>
    private async Task<IReadOnlyList<ScheduleItem>?> ItemsAsync(
        int kid,
        string culture,
        DateTime now,
        DateTime next,
        IReadOnlyList<string> kindTokens,
        int limit,
        CancellationToken ct
    )
    {
        var kinds = kindTokens
            .Select(t => t.Trim().ToLowerInvariant())
            .Where(ScheduleSettings.KindTokens.ContainsKey)
            .Select(t => ScheduleSettings.KindTokens[t])
            .ToHashSet();
        if (kinds.Count == 0 || next <= now)
            return null;

        var seconds = await settings.GetAsync(DayStripSettings.CacheSeconds, ct);
        var key = string.Join(
            '|',
            "strip",
            kid.ToString(CultureInfo.InvariantCulture),
            culture,
            next.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture),
            limit.ToString(CultureInfo.InvariantCulture),
            string.Join(',', kinds.OrderBy(k => k))
        );
        if (cache.TryGetValue(key, out CachedItems? cached) && cached is not null)
            return cached.Items;

        IReadOnlyList<ScheduleItem>? found;
        try
        {
            var result = await schedule.GetAsync(new ScheduleQuery(now, next, kinds, kid, Limit: limit), ct);
            var shown = result.Items.Where(i => i.State is ScheduleState.Live or ScheduleState.Upcoming).ToList();
            // A source failed and nothing came back: unknown, not "no events".
            found = result.Partial && shown.Count == 0 ? null : shown;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Header strip schedule unavailable; rendering the reset block alone");
            return null;
        }

        cache.Set(key, new CachedItems(found), TimeSpan.FromSeconds(seconds));
        return found;
    }
}
