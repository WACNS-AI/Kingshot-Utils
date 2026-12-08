using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Security;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Events.Controllers;

/// <summary>
/// The public sign-up pages: the open events, one event's form, the stable "next &lt;event&gt;" link, and a QR code of
/// the link. The browser keeps the member's edit token in a cookie scoped to the event; the edit link carries it to
/// another phone.
/// </summary>
[Route("sign-ups")]
[RequireFeature(EventFeatures.Signups)]
public sealed class SignupsController(
    EventStore events,
    EventTypeStore types,
    SignupService signups,
    LineupService lineups,
    RecaptchaValidator recaptcha,
    SafeSiteSettings settings,
    TimeProvider time,
    IMeAccessor meAccessor,
    IEligibility eligibility,
    ISettings catalog,
    ISignupsQuery signupsQuery
) : Controller
{
    /// <summary>The entry cookie: <c>ks_sv_{code}</c>, scoped to <c>/sign-ups</c> so the list pages can read it too.</summary>
    public const string CookiePrefix = "ks_sv_";

    /// <summary>The old name, scoped to one event page. Still read; an event page re-issues it under the new name.</summary>
    public const string LegacyCookiePrefix = "ks_su_";

    private static readonly string[] Notices =
    [
        "saved",
        "saved-unverified",
        "waitlisted",
        "updated",
        "withdrawn",
        "invalid-id",
        "not-found",
        "not-allowed",
        "closed",
        "full",
        "already",
        "invalid-answer",
        "captcha",
        "no-next",
        "bad-link",
        "link-needed",
    ];

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, int? page, int? past, string? open, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var size = s.ListPageSize;
        var now = Now;
        var all = (await types.AllAsync(ct)).ToDictionary(t => t.Id);
        var culture = CultureInfo.CurrentUICulture;

        var horizon = await catalog.GetAsync(EventSettings.SignupHorizonDays, ct);
        var upcoming = await events.UpcomingPageAsync(now, now.AddDays(horizon), PageRequest.From(page, size), ct);
        var upcomingItems = await ItemsAsync(upcoming.Items, all, now, ct);

        var pastOpen = open == "past";
        Paged<SignupListItem>? pastPage = null;
        if (pastOpen)
        {
            var closed = await events.PastPageAsync(now, PageRequest.From(past, size), ct);
            pastPage = new Paged<SignupListItem>(await ItemsAsync(closed.Items, all, now, ct), closed.Page, closed.Size, closed.Total);
        }

        var next = new List<SignupNextLink>();
        foreach (var t in all.Values.Where(t => t.Enabled))
        {
            // A type is listed when it repeats or has an event that has not ended and starts within the sign-up horizon.
            if (t.Recurrence is null && !await HasUpcomingAsync(t.Id, now, horizon, ct))
                continue;
            next.Add(new SignupNextLink(t.Slug, t.Name(culture)));
        }

        return View(
            new SignupsIndexVm(
                new Paged<SignupListItem>(upcomingItems, upcoming.Page, upcoming.Size, upcoming.Total),
                next,
                string.IsNullOrWhiteSpace(s.EventSignupsIntro) ? null : s.EventSignupsIntro,
                Notices.FirstOrDefault(n => n == done),
                pastOpen,
                pastPage
            )
        );
    }

    /// <summary>One list row per event of a known type, with its sign-up count and whether it is open.</summary>
    private async Task<List<SignupListItem>> ItemsAsync(
        IEnumerable<EventInstance> page,
        IReadOnlyDictionary<long, EventType> all,
        DateTime now,
        CancellationToken ct
    )
    {
        var rows = page.Where(e => all.ContainsKey(e.TypeId)).ToList();
        var counts = await signups.CountsAsync(rows.Select(e => e.Id), ct);
        return rows.Select(e => new SignupListItem(
                e,
                all[e.TypeId],
                counts.GetValueOrDefault(e.Id)?.In ?? 0,
                e.IsOpen(now) && all[e.TypeId].Enabled,
                counts.GetValueOrDefault(e.Id)?.Waiting ?? 0
            ))
            .ToList();
    }

    private async Task<bool> HasUpcomingAsync(long typeId, DateTime now, int horizonDays, CancellationToken ct) =>
        await events.NextForTypeAsync(typeId, now, ct) is { } next && next.StartsUtc < now.AddDays(horizonDays);

    /// <summary>
    /// My sign-ups: the entries bound to the account (upcoming or past) and, below, what this browser remembers. A signed-in visitor's
    /// <c>ks_sv_</c> entries of their own linked player are bound to the account first (when <c>events.my_signups_adopt_cookies</c> is on).
    /// </summary>
    [HttpGet("mine")]
    public async Task<IActionResult> Mine(string? tab, int? page, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, no-store";
        var me = await meAccessor.GetAsync(ct);
        var past = tab == "past";
        var device = new List<DeviceEntry>();
        var adopt = me.IsSignedIn && await catalog.GetAsync(EventSettings.MySignupsAdoptCookies, ct);
        foreach (var (code, token) in SignupCookies.Entries(Request.Cookies, PageRequest.MaxSize))
        {
            if (await events.GetByCodeAsync(code, ct) is not { Cancelled: false } ev || await types.GetAsync(ev.TypeId, ct) is not { } type)
                continue;
            if (await signups.FindByTokenAsync(ev.Id, token, ct) is not { } row)
                continue;
            if (me.UserId is { } uid && row.UserId == uid)
            {
                // Already the account's own entry: the account carries the edit right, so the cookie is dropped.
                DropCookies(ev);
                continue;
            }
            if (adopt && await TryAdoptAsync(ev, token, me, ct))
                continue;
            device.Add(new DeviceEntry(ev, type, row));
        }

        var size = (await settings.GetAsync(ct)).ListPageSize;
        var entries = me.IsSignedIn
            ? await signupsQuery.MineAsync(me, past, PageRequest.From(page, size), ct)
            : Paged<MySignup>.Of([], 0, PageRequest.From(page, size));
        return View(new MySignupsVm(me.IsSignedIn, me.UserId, past, entries, device.OrderBy(d => d.Event.StartsUtc).ToList(), Now));
    }

    /// <summary>Binds the visitor's cookie-only entry to their account when it is their own linked player's; drops the cookie when it does.</summary>
    private async Task<bool> TryAdoptAsync(EventInstance ev, string token, MeContext me, CancellationToken ct)
    {
        if (me.UserId is not { } uid)
            return false;
        var linked = me.Governors.Select(g => g.GovernorId).Concat(me.Governor is { } primary ? [primary.GovernorId] : []).Distinct();
        foreach (var governorId in linked)
        {
            if (!await signups.AdoptAsync(ev.Id, token, uid, governorId, ct))
                continue;
            DropCookies(ev);
            return true;
        }
        return false;
    }

    private void DropCookies(EventInstance ev)
    {
        Response.Cookies.Delete(CookieName(ev), new CookieOptions { Path = CookiePath });
        Response.Cookies.Delete(LegacyCookieName(ev), new CookieOptions { Path = PagePath(ev) });
    }

    /// <summary>The stable link: always opens the type's next event that has not ended.</summary>
    [HttpGet("next/{slug}")]
    public async Task<IActionResult> Next(string slug, CancellationToken ct)
    {
        if (await types.FindBySlugAsync(slug, ct) is not { } type)
            return NotFound();
        var next = await events.NextForTypeAsync(type.Id, Now, ct);
        return Redirect(next is null ? "/sign-ups?done=no-next" : "/sign-ups/" + next.Code);
    }

    [HttpGet("{code}")]
    public async Task<IActionResult> Event(string code, string? edit, string? done, CancellationToken ct)
    {
        if (await LoadAsync(code, ct) is not ({ } ev, { } type))
            return NotFound();
        var notice = Notices.FirstOrDefault(n => n == done);
        if (!string.IsNullOrEmpty(edit))
        {
            Response.Headers["Referrer-Policy"] = "no-referrer";
            Response.Headers.CacheControl = "no-store";
            if (await signups.FindByTokenAsync(ev.Id, edit, ct) is not null)
            {
                // Remember the edit token in the cookie and remove it from the URL.
                SetCookie(ev, edit, await KeepDaysAsync(ct));
                return LocalRedirect(PagePath(ev));
            }
            return LocalRedirect(PagePath(ev) + "?done=bad-link");
        }

        var token = TokenOf(ev);
        if (Request.Cookies.ContainsKey(LegacyCookieName(ev)) && !Request.Cookies.ContainsKey(CookieName(ev)))
        {
            // An old-style cookie: keep a valid token under the new name and drop the old one, so the account list can see it later.
            if (token is not null && await signups.FindByTokenAsync(ev.Id, token, ct) is not null)
                SetCookie(ev, token, await KeepDaysAsync(ct));
            Response.Cookies.Delete(LegacyCookieName(ev), new CookieOptions { Path = PagePath(ev) });
        }

        if (token is not null && await catalog.GetAsync(EventSettings.MySignupsAdoptCookies, ct))
        {
            var visitor = await meAccessor.GetAsync(ct);
            if (visitor.IsSignedIn)
                await TryAdoptAsync(ev, token, visitor, ct);
        }

        return await PageAsync(ev, type, token, notice, null, ct);
    }

    [HttpPost("{code}")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    public async Task<IActionResult> Submit(
        string code,
        [FromForm] string? governorId,
        [FromForm] int[]? hours,
        [FromForm] string? troopType,
        [FromForm] string? troopTier,
        [FromForm] string? truegold,
        [FromForm] string? note,
        CancellationToken ct
    )
    {
        if (await LoadAsync(code, ct) is not ({ } ev, { } type))
            return NotFound();
        var token = TokenOf(ev);
        var me = await meAccessor.GetAsync(ct);
        // A signed-in member with a linked player who posts no ID signs up that player (the "Change" form of the one-tap card has no ID field).
        var actor = string.IsNullOrWhiteSpace(governorId) ? SignupActor.From(me) : null;
        var input = new SignupInput(
            governorId,
            hours,
            troopType,
            ParseInt(troopTier, out var badTier),
            ParseInt(truegold, out var badTg),
            note
        );
        if (badTier || badTg)
            return await PageAsync(ev, type, token, "invalid-answer", input, ct, StatusCodes.Status400BadRequest);

        var editing = await signups.FindMineAsync(ev.Id, token, me.UserId, ct) is not null;
        if (!editing && actor is null && (await settings.GetAsync(ct)).EventSignupRecaptcha)
        {
            if (!await recaptcha.PassesAsync(Request.Form[RecaptchaValidator.FormField], ClientIp.Of(HttpContext), RecaptchaValidator.ActionSignup, ct))
                return await PageAsync(ev, type, token, "captcha", input, ct);
        }

        var outcome = await signups.SubmitAsync(ev, type, input, editing ? token : null, me, actor, ct);
        var done = await AfterSubmitAsync(ev, outcome, ct);
        if (done is not null)
            return done;

        var notice = NoticeFor(outcome.Result);
        var status = StatusFor(outcome.Result);
        return await PageAsync(ev, type, token, notice, input, ct, status);
    }

    /// <summary>The same answer for a typed sign-up and a one-tap join: a saved or updated entry redirects, a refusal shows the page again.</summary>
    private async Task<IActionResult?> AfterSubmitAsync(EventInstance ev, SignupOutcome outcome, CancellationToken ct)
    {
        switch (outcome.Result)
        {
            case SignupResult.Saved:
                SetCookie(ev, outcome.Token!, await KeepDaysAsync(ct));
                return Redirect($"/sign-ups/{ev.Code}?done={(outcome.Verified ? "saved" : "saved-unverified")}");
            case SignupResult.Waitlisted:
                SetCookie(ev, outcome.Token!, await KeepDaysAsync(ct));
                return Redirect($"/sign-ups/{ev.Code}?done=waitlisted");
            case SignupResult.Updated:
                return Redirect($"/sign-ups/{ev.Code}?done=updated");
        }

        return null;
    }

    /// <summary>
    /// One tap: signs up the linked player of the signed-in visitor with last time's answers and makes no MightPulse call.
    /// A posted governor ID is ignored. The sign-in is the bot check, so the captcha is skipped.
    /// </summary>
    [HttpPost("{code}/join")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    public async Task<IActionResult> Join(string code, CancellationToken ct)
    {
        if (await LoadAsync(code, ct) is not ({ } ev, { } type))
            return NotFound();
        var token = TokenOf(ev);
        if (!await catalog.GetAsync(EventSettings.QuickJoinEnabled, ct))
            return Redirect($"/sign-ups/{ev.Code}");
        if (!ev.IsOpen(Now) || !type.Enabled)
            return await PageAsync(ev, type, token, "closed", null, ct);
        var me = await meAccessor.GetAsync(ct);
        if (!me.IsSignedIn)
            return Redirect($"/signin?returnUrl={Uri.EscapeDataString("/sign-ups/" + ev.Code)}");
        if (SignupActor.From(me) is not { } actor)
            return Redirect($"/sign-ups/{ev.Code}?done=link-needed");

        var decision = await eligibility.EvaluateAsync(new EligibilityRequest(EligibilityActions.SignupsJoin, null), ct);
        if (!decision.Allowed)
            return await PageAsync(ev, type, token, "not-allowed", null, ct);
        if (await signups.FindMineAsync(ev.Id, token, me.UserId, ct) is not null || await signups.ExistsAsync(ev.Id, actor.Governor.GovernorId, ct))
            return Redirect($"/sign-ups/{ev.Code}?done=already");

        var days = await catalog.GetAsync(EventSettings.QuickJoinPrefillDays, ct);
        var last = await signups.LastAnswersAsync(actor.Governor.GovernorId, type, TimeSpan.FromDays(days), ct);
        if (type.AskAvailability && last?.Hours is not { Count: > 0 })
            return await PageAsync(ev, type, token, null, null, ct);

        var outcome = await signups.SubmitAsync(ev, type, last ?? new SignupInput(null, null, null, null, null, null), null, me, actor, ct);
        if (await AfterSubmitAsync(ev, outcome, ct) is { } done)
            return done;
        return await PageAsync(ev, type, token, NoticeFor(outcome.Result), null, ct, StatusFor(outcome.Result));
    }

    private static string NoticeFor(SignupResult result) =>
        result switch
        {
            SignupResult.InvalidId => "invalid-id",
            SignupResult.NotFound => "not-found",
            SignupResult.NotAllowed => "not-allowed",
            SignupResult.Closed => "closed",
            SignupResult.Full => "full",
            SignupResult.AlreadySignedUp => "already",
            _ => "invalid-answer",
        };

    private static int StatusFor(SignupResult result) =>
        result is SignupResult.InvalidId or SignupResult.InvalidAnswer ? StatusCodes.Status400BadRequest : StatusCodes.Status200OK;

    [HttpPost("{code}/withdraw")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Withdraw(string code, [FromForm] bool account, CancellationToken ct)
    {
        if (await LoadAsync(code, ct) is not ({ } ev, { } type))
            return NotFound();
        var token = TokenOf(ev);
        var me = await meAccessor.GetAsync(ct);
        // From My sign-ups the target is the account's own entry, never a cookie entry of another player this browser remembers.
        if (account && me.UserId is null)
            return Redirect($"/sign-ups/{ev.Code}");
        switch (await signups.WithdrawAsync(ev, account ? null : token, me.UserId, ct))
        {
            case SignupResult.Updated:
                if (!account)
                    DropCookies(ev);
                return Redirect($"/sign-ups/{ev.Code}?done=withdrawn");
            case SignupResult.Closed:
                return await PageAsync(ev, type, token, "closed", null, ct);
            default:
                return Redirect($"/sign-ups/{ev.Code}");
        }
    }

    /// <summary>A QR code of the event's link, for a screen in the alliance chat or a printout.</summary>
    [HttpGet("{code}/qr.svg")]
    public async Task<IActionResult> Qr(string code, CancellationToken ct)
    {
        if (await LoadAsync(code, ct) is not ({ } ev, _))
            return NotFound();
        return Content(QrCodes.Svg(AbsoluteUrl("/sign-ups/" + ev.Code)), "image/svg+xml");
    }

    /// <summary>The published lineup; 404 until the owner publishes it.</summary>
    [HttpGet("{code}/lineup")]
    public async Task<IActionResult> Lineup(string code, int? bench, CancellationToken ct)
    {
        if (await LoadAsync(code, ct) is not ({ } ev, { } type) || ev.LineupPublishedUtc is null || !type.HasTeams)
            return NotFound();
        var size = (await settings.GetAsync(ct)).ListPageSize;
        // The teams are bounded by the type (teams x rows x row size); the bench is paged in SQL.
        var placed = await lineups.PlacedAsync(ev.Id, type, ct);
        var placedSignups = await signups.ListByGovernorsAsync(ev.Id, placed.Select(p => p.GovernorId), ct);
        var lineup = LineupVm.Arrange(type, placedSignups, placed);
        var benchPage = await lineups.BenchPageAsync(ev.Id, type, PageRequest.From(bench, size), ct);
        return View(new LineupPageVm(ev, type, lineup, benchPage, AbsoluteUrl($"/sign-ups/{ev.Code}/lineup")));
    }

    [HttpGet("{code}/lineup/qr.svg")]
    public async Task<IActionResult> LineupQr(string code, CancellationToken ct)
    {
        if (await LoadAsync(code, ct) is not ({ } ev, _) || ev.LineupPublishedUtc is null)
            return NotFound();
        return Content(QrCodes.Svg(AbsoluteUrl($"/sign-ups/{ev.Code}/lineup")), "image/svg+xml");
    }

    private async Task<(EventInstance, EventType)?> LoadAsync(string code, CancellationToken ct)
    {
        if (await events.GetByCodeAsync(code, ct) is not { } ev || ev.Cancelled)
            return null;
        if (await types.GetAsync(ev.TypeId, ct) is not { } type)
            return null;
        return (ev, type);
    }

    private async Task<IActionResult> PageAsync(
        EventInstance ev,
        EventType type,
        string? token,
        string? notice,
        SignupInput? form,
        CancellationToken ct,
        int status = StatusCodes.Status200OK
    )
    {
        var me = await meAccessor.GetAsync(ct);
        var mine = await signups.FindMineAsync(ev.Id, token, me.UserId, ct);
        if (mine is not null || me.IsSignedIn)
        {
            // Razor antiforgery helpers can replace cache headers while rendering the form.
            Response.OnStarting(() =>
            {
                Response.Headers.CacheControl = "private, no-store";
                return Task.CompletedTask;
            });
        }
        var open = ev.IsOpen(Now) && type.Enabled;
        var actor = SignupActor.From(me);
        QuickJoinVm? quick = null;
        AvailabilityGridVm? grid = null;
        IReadOnlyList<GridCell> cells = [];
        if (type.AskAvailability && open)
        {
            var zone = AvailabilityGrid.ZoneOrUtc(me.IsSignedIn ? me.TimeZoneId : "UTC");
            cells = AvailabilityGrid.Cells(ev.StartsUtc, zone);
            var group = int.TryParse(await catalog.GetAsync(EventSettings.AvailabilityGroupHours, ct), NumberStyles.None, CultureInfo.InvariantCulture, out var g) ? g : 4;
            var culture = CultureInfo.CurrentUICulture;
            var chips = EventSettings
                .PresetsOf(await catalog.GetAsync(EventSettings.AvailabilityPresets, ct))
                .Select(p => new PresetChip(p.Id, p.Label(culture), p.Start, p.End, p.LocalHours()))
                .ToList();
            grid = new AvailabilityGridVm(zone.Id, UtcTime.Iso(ev.StartsUtc), group, AvailabilityGrid.Blocks(cells, group), chips, me.IsSignedIn);
        }

        if (open && mine is null && actor is not null && await catalog.GetAsync(EventSettings.QuickJoinEnabled, ct))
        {
            var decision = await eligibility.EvaluateAsync(new EligibilityRequest(EligibilityActions.SignupsJoin, null), ct);
            var days = await catalog.GetAsync(EventSettings.QuickJoinPrefillDays, ct);
            var last = await signups.LastAnswersAsync(actor.Governor.GovernorId, type, TimeSpan.FromDays(days), ct);
            var needsHours = type.AskAvailability && last?.Hours is not { Count: > 0 };
            var answers = last ?? new SignupInput(null, null, null, null, null, null);
            var g = actor.Governor;
            quick = new QuickJoinVm(
                g.OptedOut ? null : g.Nickname,
                g.GovernorId,
                g.OptedOut ? null : g.Kid,
                g.OptedOut ? null : actor.AllianceTag,
                answers,
                answers.Hours is { Count: > 0 } ? AvailabilityGrid.Summarize(answers.Hours, cells) : "",
                needsHours,
                decision
            );
        }

        var inCount = await signups.CountAsync(ev.Id, ct);
        var waiting = await signups.CountWaitingAsync(ev.Id, ct);
        var full = type.MaxSignups > 0 && inCount >= type.MaxSignups;
        var canWait = full && type.WaitlistEnabled && (type.WaitlistMax == 0 || waiting < type.WaitlistMax);
        var position = mine is { State: SignupState.Waitlist } ? await signups.WaitlistPositionAsync(mine.Id, ct) : (int?)null;
        var byPower = await catalog.GetAsync(EventSettings.WaitlistOrder, ct) == EventSettings.OrderStrongest;
        var siteKey = open && mine is null && actor is null && (await settings.GetAsync(ct)).EventSignupRecaptcha ? await recaptcha.WidgetAsync(ct) : null;
        if (siteKey is not null)
            SecurityHeaders.AllowRecaptcha(HttpContext);
        Response.StatusCode = status;
        return View(
            "Event",
            new SignupPageVm(
                ev,
                type,
                inCount,
                open,
                mine,
                mine is null ? null : token,
                AbsoluteUrl("/sign-ups/" + ev.Code),
                siteKey,
                notice,
                form,
                ev.LineupPublishedUtc is not null,
                quick,
                grid,
                me.IsSignedIn,
                actor is not null,
                new WaitlistVm(waiting, full, canWait, position is > 0 ? position : null, byPower)
            )
        );
    }

    private static int? ParseInt(string? value, out bool bad)
    {
        bad = false;
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            return n;
        bad = true;
        return null;
    }

    public static string CookieName(EventInstance ev) => CookiePrefix + ev.Code;

    public static string LegacyCookieName(EventInstance ev) => LegacyCookiePrefix + ev.Code;

    private const string CookiePath = "/sign-ups";

    private static string PagePath(EventInstance ev) => "/sign-ups/" + ev.Code;

    /// <summary>The visitor's entry token: the new cookie, else the old one.</summary>
    private string? TokenOf(EventInstance ev) => Request.Cookies[CookieName(ev)] ?? Request.Cookies[LegacyCookieName(ev)];

    private Task<int> KeepDaysAsync(CancellationToken ct) => catalog.GetAsync(EventSettings.EditCookieKeepDays, ct);

    private void SetCookie(EventInstance ev, string token, int keepDays) =>
        Response.Cookies.Append(
            CookieName(ev),
            token,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Path = CookiePath,
                Expires = new DateTimeOffset(ev.EndsUtc.AddDays(keepDays), TimeSpan.Zero),
                IsEssential = true,
            }
        );

    private string AbsoluteUrl(string path) => $"{Request.Scheme}://{Request.Host}{Request.PathBase}{path}";
}
