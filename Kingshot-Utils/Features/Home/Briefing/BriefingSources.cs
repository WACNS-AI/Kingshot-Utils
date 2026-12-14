using System.Globalization;
using Kingshot_Utils.Components;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Localization;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Home;

/// <summary>One unread alert about a player or alliance I track, as the briefing needs it. S4 (<c>IMyTargets</c>) fills <see cref="IBriefingAlerts"/> when it lands.</summary>
public sealed record BriefAlert(string Key, DateTimeOffset CreatedUtc, string Sentence, string Href, bool Anomaly);

/// <summary>Where the <c>target</c> source gets its alerts. Until S4's target alerts ship the registered one returns none, so that source gives no cards.</summary>
public interface IBriefingAlerts
{
    Task<IReadOnlyList<BriefAlert>> UnreadAsync(MeContext me, CancellationToken ct);
}

public sealed class NoBriefingAlerts : IBriefingAlerts
{
    public Task<IReadOnlyList<BriefAlert>> UnreadAsync(MeContext me, CancellationToken ct) => Task.FromResult<IReadOnlyList<BriefAlert>>([]);
}

/// <summary>What every source reads: the shared inputs Home loads once (stored copies and SQL only; no source calls the game API).</summary>
public sealed record BriefingContext(
    MeContext Me,
    DateTimeOffset Now,
    ScheduleResult Schedule,
    KvkVm? Kvk,
    IReadOnlyList<MySignup> MySignups,
    GiftCodes.GiftCardVm? Gift,
    IReadOnlyList<BriefAlert> Alerts,
    BriefingRules Rules
);

/// <summary>One per kind; Q2 adds kinds by adding a source.</summary>
public interface IBriefingSource
{
    BriefKind Kind { get; }

    Task<IReadOnlyList<BriefCandidate>> GetAsync(BriefingContext ctx, CancellationToken ct);
}

internal static class BriefSource
{
    public static readonly IReadOnlyList<BriefCandidate> None = [];

    public static string Title(IStringLocalizer l, ScheduleItem item) =>
        item.TitleKey is { } key ? l[key, item.TitleArgs.Cast<object>().ToArray()].Value : EventNames.Display(l, item.Title);

    public static DateTimeOffset? ParseIso(string? iso) =>
        DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;

    /// <summary>The key lineup and sign-up cards use for an event, so de-duplication matches whichever source made the item.</summary>
    public static string DedupeKey(ScheduleItem item) => item.EventId is { } id ? "evt:" + Inv(id) : item.Key;

    public static string Inv(long n) => n.ToString(CultureInfo.InvariantCulture);
}

// ------------------------------------------------------------------------------------------------ kvk --

/// <summary>The live KvK prep day, else the next one (S9 section 4.2). Needs a matchup in the stored KvK copy; the KvK pages are open, so no gate.</summary>
public sealed class KvkBriefingSource(IStringLocalizer<SharedResource> l) : IBriefingSource
{
    public BriefKind Kind => BriefKind.Kvk;

    public Task<IReadOnlyList<BriefCandidate>> GetAsync(BriefingContext ctx, CancellationToken ct)
    {
        if (ctx.Kvk is not { Bye: false, Days.Count: > 0 } kvk)
            return Task.FromResult(BriefSource.None);
        var href = "/kvk/" + BriefSource.Inv(kvk.Kid);
        var season = kvk.Season is { } s ? BriefSource.Inv(s) : "-";

        // Two prep days "live" at once is bad data: S5 takes the first, so does this.
        if (kvk.Days.FirstOrDefault(d => d.Status == KvkDayStatus.InProgress) is { } live)
        {
            var theme = Theme(live);
            var title = LiveTitle(kvk, live, theme);
            var tally = Tally(kvk);
            var end = BriefSource.ParseIso(live.EndIso);
            var meta = end is { } at
                ? tally is null
                    ? l["Home.Brief.Kvk.MetaEnds", BriefingText.Relative(l, at - ctx.Now)].Value
                    : l["Home.Brief.Kvk.MetaLive", tally, BriefingText.Relative(l, at - ctx.Now)].Value
                : tally;
            var card = new KBriefCardVm(href, "battle", l["Home.Brief.Kvk.TopNow"].Value, title, meta, l["Home.Brief.Kvk.Open"].Value, false, "kvk");
            var key = $"kvk:{kvk.Kid.ToString(CultureInfo.InvariantCulture)}:{season}:{live.Day.ToString(CultureInfo.InvariantCulture)}";
            return One(new BriefCandidate(key, BriefKind.Kvk, end, true, false, key, card));
        }

        var next = kvk.Days.Where(d => d.Status == KvkDayStatus.Soon && d.BeginIso is not null).OrderBy(d => d.Day).FirstOrDefault();
        if (next is null || BriefSource.ParseIso(next.BeginIso) is not { } begin)
            return Task.FromResult(BriefSource.None);
        var nextTheme = Theme(next);
        var when = BriefingText.Relative(l, begin - ctx.Now);
        var nextTitle = nextTheme is null
            ? l["Home.Brief.Kvk.TitleNext", next.Numeral, when].Value
            : l["Home.Brief.Kvk.TitleNextThemed", next.Numeral, nextTheme, when].Value;
        var meta2 = Tally(kvk) ?? l["Home.Brief.Kvk.FirstDay"].Value;
        var nextCard = new KBriefCardVm(href, "battle", l["Home.Brief.Kvk.TopNext"].Value, nextTitle, meta2, l["Home.Brief.Kvk.Open"].Value, false, "kvk");
        var nextKey = $"kvk:{kvk.Kid.ToString(CultureInfo.InvariantCulture)}:{season}:{next.Day.ToString(CultureInfo.InvariantCulture)}";
        return One(new BriefCandidate(nextKey, BriefKind.Kvk, begin, false, false, nextKey, nextCard));
    }

    private static Task<IReadOnlyList<BriefCandidate>> One(BriefCandidate c) => Task.FromResult<IReadOnlyList<BriefCandidate>>([c]);

    /// <summary>The day's short theme name, or null when the day has none (the title then says "Prep day III").</summary>
    private string? Theme(KvkDayVm day)
    {
        if (string.IsNullOrEmpty(day.ThemeKey))
            return null;
        var text = l[day.ThemeKey];
        return text.ResourceNotFound ? null : text.Value;
    }

    private string LiveTitle(KvkVm kvk, KvkDayVm live, string? theme)
    {
        var part = kvk.Verdict.Parts.FirstOrDefault(p => p.Id == KvkVerdictBuilder.NeedId);
        if (part is not null && part.Args.TryGetValue("points", out var raw) && raw is long points)
        {
            var shown = BriefingText.Points(l, points);
            var need = part.TextKey == "Kvk.Verdict.Need";
            return theme is null
                ? l[need ? "Home.Brief.Kvk.TitleNeedPlain" : "Home.Brief.Kvk.TitleLeadPlain", live.Numeral, shown].Value
                : l[need ? "Home.Brief.Kvk.TitleNeed" : "Home.Brief.Kvk.TitleLead", theme, shown].Value;
        }

        return l["Home.Brief.Kvk.TitleLive", live.Numeral].Value;
    }

    /// <summary>"We lead 2–0": only once a prep day has a known result.</summary>
    private string? Tally(KvkVm kvk)
    {
        var won = kvk.DaysWon;
        var lost = kvk.DaysLost;
        if (won + lost == 0)
            return null;
        return won > lost ? l["Home.Brief.Kvk.TallyLead", won, lost].Value
            : won < lost ? l["Home.Brief.Kvk.TallyTrail", won, lost].Value
            : l["Home.Brief.Kvk.TallyLevel", won, lost].Value;
    }
}

// ------------------------------------------------------------------------------------------------ lineup --

/// <summary>My published lineup slot in an event that has not ended (needs <c>events.signups</c>).</summary>
public sealed class LineupBriefingSource(IAccessService access, IStringLocalizer<SharedResource> l) : IBriefingSource
{
    public BriefKind Kind => BriefKind.Lineup;

    public async Task<IReadOnlyList<BriefCandidate>> GetAsync(BriefingContext ctx, CancellationToken ct)
    {
        if (!await access.CanAsync(EventFeatures.Signups, ct))
            return BriefSource.None;
        var now = ctx.Now.UtcDateTime;
        var list = new List<BriefCandidate>();
        foreach (var mine in ctx.MySignups)
        {
            if (mine.Slot is not { } slot || mine.WaitlistPosition is not null || mine.Event.Cancelled || mine.Event.IsOver(now))
                continue;
            var start = BriefingText.AsUtc(mine.Event.StartsUtc);
            var end = BriefingText.AsUtc(mine.Event.EndsUtc);
            var live = ctx.Now >= start;
            var name = mine.Type.Name(CultureInfo.CurrentUICulture);
            var title = slot.Bench ? l["Home.Brief.Lineup.TitleBench"].Value
                : slot.Captain ? l["Home.Brief.Lineup.TitleCaptain", slot.TeamLabel].Value
                : l["Home.Brief.Lineup.TitleRow", slot.TeamLabel, slot.RowLabel].Value;
            var meta = live
                ? l["Home.Brief.Lineup.MetaLive", BriefingText.Relative(l, end - ctx.Now)].Value
                : l["Home.Brief.Lineup.Meta", BriefingText.Relative(l, start - ctx.Now), BriefingText.Local(start, ctx.Me)].Value;
            var card = new KBriefCardVm(
                "/sign-ups/" + mine.Event.Code,
                "info",
                l["Home.Brief.Lineup.Top", name, BriefingText.Utc(start)].Value,
                title,
                meta,
                l["Home.Brief.Lineup.Open"].Value,
                false,
                "lineup"
            );
            var key = "evt:" + BriefSource.Inv(mine.Event.Id);
            list.Add(new BriefCandidate("lineup:" + key, BriefKind.Lineup, live ? end : start, live, true, key, card));
        }

        return list;
    }
}

// ------------------------------------------------------------------------------------------------ codes --

/// <summary>One card when my player has unclaimed active codes and no claim run is going (needs <c>giftcodes.list</c>).</summary>
public sealed class CodesBriefingSource(IAccessService access, IStringLocalizer<SharedResource> l) : IBriefingSource
{
    public BriefKind Kind => BriefKind.Codes;

    /// <summary>The codes a claim would try now; zero when there is no player, a run is going, or nothing is left.</summary>
    public static int Unclaimed(GiftCodes.GiftCardVm? gift) =>
        gift is { State: GiftPanelState.Registered or GiftPanelState.Paused, Run: not { Active: true } } ? gift.ToClaim : 0;

    public async Task<IReadOnlyList<BriefCandidate>> GetAsync(BriefingContext ctx, CancellationToken ct)
    {
        var n = Unclaimed(ctx.Gift);
        if (n <= 0 || ctx.Gift is not { } gift || !await access.CanAsync(GiftCodeFeatures.List, ct))
            return BriefSource.None;
        var expiry = gift.SoonestUnclaimedExpiryUtc;
        var meta = expiry is { } at && at > ctx.Now
            ? l["Home.Brief.Codes.Expires", BriefingText.Relative(l, at - ctx.Now)].Value
            : gift.Newest is { } head
                ? l["Home.Brief.Codes.Newest", BriefingText.Isolate(head.Code)].Value
                : null;
        var allowed = gift.ClaimAll.Allowed;
        var card = new KBriefCardVm(
            "/#gift-card",
            "gift",
            l["Home.Brief.Codes.Top"].Value,
            l[Plural.Key("Home.Brief.Codes.Title", n), n].Value,
            meta,
            allowed ? l["Home.Brief.Codes.ClaimAll", n].Value : l["Home.Brief.Codes.Open"].Value,
            true,
            "codes"
        );
        return [new BriefCandidate("codes", BriefKind.Codes, expiry is { } soon && soon > ctx.Now ? soon : null, false, true, null, card)];
    }
}

// ------------------------------------------------------------------------------------------------ signup --

/// <summary>Open sign-ups I may join and have not, plus my waitlisted entries (needs <c>events.signups</c>).</summary>
public sealed class SignupBriefingSource(
    IAccessService access,
    IEligibility eligibility,
    ISignupsQuery signups,
    EventStore events,
    IStringLocalizer<SharedResource> l
) : IBriefingSource
{
    public BriefKind Kind => BriefKind.Signup;

    /// <summary>A join card is offered only while sign-ups are open for the event and there is a place or a waitlist to take.</summary>
    public static bool CanJoin(SignupSummary? summary) =>
        summary is { Open: true } && (summary.Cap is not { } cap || summary.InCount < cap || summary.WaitlistAllowed);

    public async Task<IReadOnlyList<BriefCandidate>> GetAsync(BriefingContext ctx, CancellationToken ct)
    {
        if (!await access.CanAsync(EventFeatures.Signups, ct))
            return BriefSource.None;
        var now = ctx.Now.UtcDateTime;
        var list = new List<BriefCandidate>();
        var mineIds = ctx.MySignups.Select(m => m.Event.Id).ToHashSet();

        // My waiting entries: the place in the queue is the news.
        foreach (var mine in ctx.MySignups.Where(m => m.WaitlistPosition is not null && m.Event.IsOpen(now)))
        {
            var close = BriefingText.AsUtc(mine.Event.DeadlineUtc);
            var name = mine.Type.Name(CultureInfo.CurrentUICulture);
            var card = new KBriefCardVm(
                "/sign-ups/" + mine.Event.Code,
                "win",
                l["Home.Brief.Signup.Top"].Value,
                l["Home.Brief.Signup.Title", name, BriefingText.Relative(l, close - ctx.Now)].Value,
                l["Home.Brief.Signup.Waitlist", mine.WaitlistPosition!.Value].Value,
                l["Home.Brief.Signup.See"].Value,
                false,
                "signup"
            );
            list.Add(new BriefCandidate("signup:evt:" + BriefSource.Inv(mine.Event.Id), BriefKind.Signup, close, false, true, "evt:" + BriefSource.Inv(mine.Event.Id), card));
        }

        var open = ctx
            .Schedule.Items.Where(i => i is { SignupOpen: true, EventId: not null } && i.State == ScheduleState.Upcoming && !mineIds.Contains(i.EventId!.Value))
            .ToList();
        if (open.Count == 0)
            return list;
        var decision = await eligibility.EvaluateForAsync(new EligibilityRequest(EligibilityActions.SignupsJoin, null), ctx.Me, ct);
        if (!decision.Allowed)
            return list;
        var ids = open.Select(i => i.EventId!.Value).Distinct().ToArray();
        var found = (await events.GetManyAsync(ids, ct)).ToDictionary(e => e.Id);
        var summaries = await signups.SummariesAsync(ids, ctx.Me, ct);
        foreach (var item in open)
        {
            var id = item.EventId!.Value;
            if (!found.TryGetValue(id, out var ev) || !ev.IsOpen(now))
                continue;
            var close = BriefingText.AsUtc(ev.DeadlineUtc);
            var summary = summaries.GetValueOrDefault(id);
            // Not joinable (sign-ups closed or disabled for this type, or full with no waitlist): no card.
            if (!CanJoin(summary))
                continue;
            var meta = summary.Cap is { } cap ? l["Home.Brief.Signup.Places", summary.InCount, cap].Value
                : l["Home.Brief.Signup.PlacesOpen", summary.InCount].Value;
            var card = new KBriefCardVm(
                "/sign-ups/" + ev.Code,
                "win",
                l["Home.Brief.Signup.Top"].Value,
                l["Home.Brief.Signup.Title", BriefSource.Title(l, item), BriefingText.Relative(l, close - ctx.Now)].Value,
                meta,
                l["Home.Brief.Signup.Join"].Value,
                false,
                "signup"
            );
            list.Add(new BriefCandidate("signup:" + item.Key, BriefKind.Signup, close, false, false, BriefSource.DedupeKey(item), card));
        }

        return list;
    }
}

// ------------------------------------------------------------------------------------------------ event --

/// <summary>Game, owner and Bear Hunt schedule items of my kingdom and alliance (needs <c>events.calendar</c>). KvK days and the daily reset are not events here: the KvK source and the strip own them.</summary>
public sealed class EventBriefingSource(IAccessService access, IStringLocalizer<SharedResource> l) : IBriefingSource
{
    private static readonly IReadOnlySet<ScheduleKind> Kinds = new HashSet<ScheduleKind> { ScheduleKind.ApiEvent, ScheduleKind.OwnerEvent, ScheduleKind.BearHunt };

    public BriefKind Kind => BriefKind.Event;

    public async Task<IReadOnlyList<BriefCandidate>> GetAsync(BriefingContext ctx, CancellationToken ct)
    {
        if (!await access.CanAsync(EventFeatures.Calendar, ct))
            return BriefSource.None;
        var list = new List<BriefCandidate>();
        foreach (var item in ctx.Schedule.Items.Where(i => Kinds.Contains(i.Kind) && i.State is ScheduleState.Upcoming or ScheduleState.Live))
        {
            var live = item.State == ScheduleState.Live;
            var start = BriefingText.AsUtc(item.StartsUtc);
            DateTimeOffset? deadline = live ? item.EndsUtc is { } end ? BriefingText.AsUtc(end) : null : start;
            var name = BriefSource.Title(l, item);
            var title = live
                ? l["Home.Brief.Event.TitleLive", name].Value
                : l["Home.Brief.Event.Title", name, BriefingText.Relative(l, start - ctx.Now)].Value;
            var card = new KBriefCardVm(
                "/events",
                "info",
                l["Home.Brief.Event.Top", name, BriefingText.Utc(start)].Value,
                title,
                l["Home.Brief.Event.Meta", BriefingText.Local(start, ctx.Me)].Value,
                l["Home.Brief.Event.Open"].Value,
                false,
                "event"
            );
            list.Add(new BriefCandidate("event:" + item.Key, BriefKind.Event, deadline, live, false, BriefSource.DedupeKey(item), card));
        }

        return list;
    }
}

// ------------------------------------------------------------------------------------------------ target --

/// <summary>Unread alerts about my targets whose change is an anomaly (needs <c>insights.anomalies</c>). Gives nothing until S4's target alerts feed <see cref="IBriefingAlerts"/>.</summary>
public sealed class TargetBriefingSource(IAccessService access, IStringLocalizer<SharedResource> l) : IBriefingSource
{
    public BriefKind Kind => BriefKind.Target;

    public async Task<IReadOnlyList<BriefCandidate>> GetAsync(BriefingContext ctx, CancellationToken ct)
    {
        if (ctx.Alerts.Count == 0 || !await access.CanAsync("insights.anomalies", ct))
            return BriefSource.None;
        var horizon = TimeSpan.FromHours(ctx.Rules.HorizonHours.GetValueOrDefault(BriefKind.Target));
        var list = new List<BriefCandidate>();
        foreach (var alert in ctx.Alerts.Where(a => a.Anomaly))
        {
            var card = new KBriefCardVm(
                alert.Href,
                "info",
                l["Home.Brief.Target.Top"].Value,
                alert.Sentence,
                l["Home.Brief.Target.Meta", BriefingText.Relative(l, ctx.Now - alert.CreatedUtc)].Value,
                l["Home.Brief.Target.See"].Value,
                false,
                "target"
            );
            list.Add(new BriefCandidate("target:" + alert.Key, BriefKind.Target, alert.CreatedUtc + horizon, false, true, null, card));
        }

        return list;
    }
}

// ------------------------------------------------------------------------------------------------ verify --

/// <summary>"Verify your player to claim all codes at once": only for a linked, unverified player who has codes waiting.</summary>
public sealed class VerifyBriefingSource(IStringLocalizer<SharedResource> l) : IBriefingSource
{
    public BriefKind Kind => BriefKind.Verify;

    public Task<IReadOnlyList<BriefCandidate>> GetAsync(BriefingContext ctx, CancellationToken ct)
    {
        if (ctx.Me.Level != VerificationLevel.Linked || CodesBriefingSource.Unclaimed(ctx.Gift) <= 0)
            return Task.FromResult(BriefSource.None);
        var card = new KBriefCardVm(
            "/account/verify",
            null,
            l["Home.Brief.Verify.Top"].Value,
            l["Home.Brief.Verify.Title"].Value,
            l["Home.Brief.Verify.Meta"].Value,
            l["Home.Brief.Verify.Go"].Value,
            false,
            "verify"
        );
        return Task.FromResult<IReadOnlyList<BriefCandidate>>([new BriefCandidate("verify", BriefKind.Verify, null, false, true, null, card)]);
    }
}
