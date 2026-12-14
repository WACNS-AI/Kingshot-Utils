using System.Globalization;
using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Home;

/// <summary>The hero of Home (S9 section 4.2): the pill, the greeting, the lead and the ranked cards. <see cref="Enabled"/> false means the owner switched the cards off.</summary>
/// <param name="Pill">The one line above the title, or null.</param>
/// <param name="EmptyText">"Nothing needs you right now." when no card scored above the floor.</param>
/// <param name="NextText">The next schedule item for the empty line, with <see cref="NextHref"/>.</param>
public sealed record BriefingVm(
    bool Enabled,
    string? Pill,
    bool PillLive,
    string? Greeting,
    string Lead,
    IReadOnlyList<KBriefCardVm> Cards,
    string? EmptyText,
    string? NextText,
    string? NextHref
);

/// <summary>The admin "Card preview": every candidate for the signed-in owner with its factors and what happened to it.</summary>
public sealed record BriefingPreviewVm(DateTimeOffset Now, BriefingRules Rules, IReadOnlyList<BriefExplanation> Rows, bool SignedIn, bool HasPlayer);

/// <summary>The greeting words' hours, from the three <c>home.greeting.*_from</c> settings.</summary>
public sealed record GreetingHours(int Morning, int Afternoon, int Evening)
{
    /// <summary>Used when the owner's three hours do not rise (the catalog checks each number, not the three together).</summary>
    public static GreetingHours Default { get; } = new(5, 12, 18);

    public static GreetingHours Of(int morning, int afternoon, int evening) =>
        morning < afternoon && afternoon < evening ? new GreetingHours(morning, afternoon, evening) : Default;

    /// <summary><c>morning</c>, <c>afternoon</c> or <c>evening</c> for a local hour (the hours before the morning count as evening).</summary>
    public string PartOf(int hour) =>
        hour >= Morning && hour < Afternoon ? "Morning"
        : hour >= Afternoon && hour < Evening ? "Afternoon"
        : "Evening";
}

/// <summary>Loads the briefing's inputs once, runs the seven sources and ranks their candidates. Reads stored data and SQL only (the caller runs it inside <see cref="StoredOnly"/>).</summary>
public sealed class BriefingService(
    IEnumerable<IBriefingSource> sources,
    IScheduleService schedule,
    KvkService kvk,
    ISignupsQuery signups,
    IBriefingAlerts alerts,
    IAccessService access,
    ISettings settings,
    IStringLocalizer<SharedResource> l,
    TimeProvider time,
    ILogger<BriefingService> logger
)
{
    public async Task<BriefingVm> BuildAsync(MeContext me, GiftCodes.GiftCardVm? gift, CancellationToken ct)
    {
        var ctx = await ContextAsync(me, gift, ct);
        var enabled = await settings.GetAsync(HomeSettings.BriefEnabled, ct);
        var cards = new List<BriefCandidate>();
        if (enabled)
            cards.AddRange(BriefingRanker.Rank(await CandidatesAsync(ctx, ct), ctx.Rules, ctx.Now));
        return await HeroAsync(ctx, enabled, cards, ct);
    }

    public async Task<BriefingPreviewVm> PreviewAsync(MeContext me, GiftCodes.GiftCardVm? gift, CancellationToken ct)
    {
        var ctx = await ContextAsync(me, gift, ct);
        var rows = BriefingRanker.Explain(await CandidatesAsync(ctx, ct), ctx.Rules, ctx.Now);
        return new BriefingPreviewVm(ctx.Now, ctx.Rules, rows, me.IsSignedIn, me.Governor is not null);
    }

    // ---------------------------------------------------------------- rules --

    /// <summary>The ranking numbers from the settings catalog (a changed setting applies at once).</summary>
    public async Task<BriefingRules> RulesAsync(CancellationToken ct) => await LoadRulesAsync(settings, ct);

    public static async Task<BriefingRules> LoadRulesAsync(ISettings settings, CancellationToken ct)
    {
        var weight = new Dictionary<BriefKind, double>();
        var horizon = new Dictionary<BriefKind, double>();
        foreach (var kind in Enum.GetValues<BriefKind>())
        {
            weight[kind] = (double)await settings.GetAsync(HomeSettings.BriefWeight[kind], ct);
            // The verify card has no deadline, so its horizon is never read; the number only keeps the table complete.
            horizon[kind] = HomeSettings.BriefHorizon.TryGetValue(kind, out var key) ? await settings.GetAsync(key, ct) : 1;
        }

        return new BriefingRules(
            weight,
            horizon,
            (double)await settings.GetAsync(HomeSettings.BriefLiveUrgency, ct),
            (double)await settings.GetAsync(HomeSettings.BriefUrgencyBoost, ct),
            (double)await settings.GetAsync(HomeSettings.BriefPersonalMultiplier, ct),
            (double)await settings.GetAsync(HomeSettings.BriefMinScore, ct),
            await settings.GetAsync(HomeSettings.BriefMaxCards, ct),
            await settings.GetAsync(HomeSettings.BriefMaxPerKind, ct),
            ParseKindOrder(await settings.GetAsync(HomeSettings.BriefKindOrder, ct))
        );
    }

    /// <summary>The kinds in the owner's order; a name that is not a kind is skipped and a kind left out goes last, in its usual place.</summary>
    public static IReadOnlyList<BriefKind> ParseKindOrder(IEnumerable<string> names)
    {
        var order = new List<BriefKind>();
        foreach (var name in names)
            if (Enum.TryParse<BriefKind>(name, true, out var kind) && !order.Contains(kind))
                order.Add(kind);
        order.AddRange(Enum.GetValues<BriefKind>().Where(k => !order.Contains(k)));
        return order;
    }

    // ---------------------------------------------------------------- inputs --

    private async Task<BriefingContext> ContextAsync(MeContext me, GiftCodes.GiftCardVm? gift, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var rules = await RulesAsync(ct);
        var horizon = Math.Max(1, rules.HorizonHours.Values.DefaultIfEmpty(1).Max());
        var result = await TryAsync("briefing schedule", () => schedule.GetAsync(new ScheduleQuery(now.UtcDateTime.AddDays(-1), now.UtcDateTime.AddHours(horizon), null, me.Kingdom?.Kid, me.Alliance?.Aid), ct))
            ?? new ScheduleResult([], true, new Dictionary<ScheduleKind, DateTimeOffset?>());
        KvkVm? stored = null;
        if (me.Kingdom?.Kid is { } kid)
        {
            stored = (await TryAsync("briefing kvk", () => kvk.GetAsync(kid, ct)))?.Model;
            // The stored copy keeps the day statuses of its last read; settle them against this clock so a day that has ended is not "live".
            if (stored is not null)
                stored = KvkDaySettler.Settle(stored, now);
        }
        IReadOnlyList<MySignup> mine = [];
        if (me.IsSignedIn && await access.CanAsync(EventFeatures.Signups, ct))
            mine = (await TryAsync("briefing signups", () => signups.MineAsync(me, false, new PageRequest(1, 20), ct)))?.Items ?? [];
        var unread = await TryAsync("briefing alerts", () => alerts.UnreadAsync(me, ct)) ?? [];
        return new BriefingContext(me, now, result, stored, mine, gift, unread, rules);
    }

    private async Task<IReadOnlyList<BriefCandidate>> CandidatesAsync(BriefingContext ctx, CancellationToken ct)
    {
        var all = new List<BriefCandidate>();
        foreach (var source in sources)
            all.AddRange(await TryAsync("briefing source " + source.Kind, () => source.GetAsync(ctx, ct)) ?? []);
        return all;
    }

    // ---------------------------------------------------------------- hero --

    private async Task<BriefingVm> HeroAsync(BriefingContext ctx, bool enabled, List<BriefCandidate> cards, CancellationToken ct)
    {
        var greeting = await GreetingAsync(ctx, ct);
        var pill = await PillAsync(ctx, ct);
        var views = cards.Select((c, i) => i == 0 ? c.Card with { ActionFilled = true } : c.Card).ToList();
        string? emptyText = null;
        string? nextText = null;
        string? nextHref = null;
        string lead;
        if (!enabled)
            lead = "";
        else if (cards.Count == 0)
        {
            lead = l["Home.Brief.Lead.Clear"].Value;
            emptyText = l["Home.Brief.Empty"].Value;
            if (NextItem(ctx) is { } next)
            {
                var start = BriefingText.AsUtc(next.StartsUtc);
                nextText = l["Home.Brief.Empty.Next", BriefSource.Title(l, next), BriefingText.Local(start, ctx.Me), BriefingText.Utc(start)].Value;
                nextHref = "/events";
            }
        }
        else
        {
            var reset = ctx.Schedule.Items.Where(i => i.Kind == ScheduleKind.DailyReset && BriefingText.AsUtc(i.StartsUtc) > ctx.Now).OrderBy(i => i.StartsUtc).FirstOrDefault();
            var before = reset is null ? 0 : cards.Count(c => c.DeadlineUtc is { } d && d < BriefingText.AsUtc(reset.StartsUtc));
            lead = before > 0 ? l[Plural.Key("Home.Brief.Lead.Count", before), before].Value : l["Home.Brief.Lead.Upcoming"].Value;
        }

        return new BriefingVm(enabled, pill.Text, pill.Live, greeting, lead, views, emptyText, nextText, nextHref);
    }

    private async Task<string?> GreetingAsync(BriefingContext ctx, CancellationToken ct)
    {
        if (!await settings.GetAsync(HomeSettings.GreetingEnabled, ct))
            return null;
        var g = ctx.Me.Governor;
        var name = g is { OptedOut: false, Nickname: { Length: > 0 } nick } ? nick : ctx.Me.DisplayName;
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var hours = GreetingHours.Of(
            await settings.GetAsync(HomeSettings.GreetingMorningFrom, ct),
            await settings.GetAsync(HomeSettings.GreetingAfternoonFrom, ct),
            await settings.GetAsync(HomeSettings.GreetingEveningFrom, ct)
        );
        return l["Home.Brief.Greeting." + hours.PartOf(BriefingText.LocalHour(ctx.Now, ctx.Me)), BriefingText.Isolate(name)].Value;
    }

    /// <summary>A live KvK prep day; else a live schedule item of my kingdom; else the next item within <c>home.brief.pill_next_hours</c>; else none.</summary>
    private async Task<(string? Text, bool Live)> PillAsync(BriefingContext ctx, CancellationToken ct)
    {
        if (ctx.Kvk is { Bye: false } k && k.Days.FirstOrDefault(d => d.Status == KvkDayStatus.InProgress) is { } day)
            return (l["Home.Brief.Pill.Kvk", day.Numeral].Value, true);
        var items = ctx.Schedule.Items.Where(i => i.Kind is not (ScheduleKind.DailyReset or ScheduleKind.KvkDay)).OrderBy(i => i.StartsUtc).ToList();
        if (items.FirstOrDefault(i => i.State == ScheduleState.Live) is { } live)
            return (l["Home.Brief.Pill.Live", BriefSource.Title(l, live)].Value, true);
        var hours = await settings.GetAsync(HomeSettings.BriefPillNextHours, ct);
        if (hours > 0)
        {
            var limit = ctx.Now.AddHours(hours);
            if (items.FirstOrDefault(i => i.State == ScheduleState.Upcoming && BriefingText.AsUtc(i.StartsUtc) <= limit) is { } next)
                return (l["Home.Brief.Pill.Next", BriefSource.Title(l, next), BriefingText.Relative(l, BriefingText.AsUtc(next.StartsUtc) - ctx.Now)].Value, false);
        }

        return (null, false);
    }

    private static ScheduleItem? NextItem(BriefingContext ctx) =>
        ctx.Schedule.Items.Where(i => i.State == ScheduleState.Upcoming && i.Kind != ScheduleKind.DailyReset).OrderBy(i => i.StartsUtc).FirstOrDefault();

    private async Task<T?> TryAsync<T>(string what, Func<Task<T>> run)
        where T : class
    {
        try
        {
            return await run();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One input failing only costs the cards that need it; the rest of the briefing still renders.
            logger.LogWarning(ex, "Home {What} failed", what);
            return null;
        }
    }
}
