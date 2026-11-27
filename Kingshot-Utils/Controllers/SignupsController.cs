using System.Globalization;
using Kingshot_Utils.Access;
using Kingshot_Utils.Events;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

/// <summary>One event on the public list.</summary>
public sealed record SignupListItem(EventInstance Event, EventType Type, long Count, bool Open);

/// <summary>One type with a "next" link (it has an upcoming event or a repeat rule).</summary>
public sealed record SignupNextLink(string Slug, string Name);

/// <summary>The published lineup page.</summary>
/// <param name="Bench">One page of the bench (the players without a place), from the database.</param>
public sealed record LineupPageVm(EventInstance Event, EventType Type, LineupVm Lineup, Paged<LineupMember> Bench, string PageUrl);

/// <param name="Events">The upcoming and open events, one page.</param>
/// <param name="Past">The past events, one page; null unless <paramref name="PastOpen"/>.</param>
public sealed record SignupsIndexVm(
    Paged<SignupListItem> Events,
    IReadOnlyList<SignupNextLink> Next,
    string? Intro,
    string? Notice,
    bool PastOpen,
    Paged<SignupListItem>? Past
);

/// <param name="Mine">The visitor's own entry (from the edit cookie or edit link), or null.</param>
/// <param name="EditToken">The visitor's token, for the "copy your edit link" button; null without an entry.</param>
/// <param name="Form">What was typed, when the form is shown again after a refusal.</param>
public sealed record SignupPageVm(
    EventInstance Event,
    EventType Type,
    long Count,
    bool Open,
    Signup? Mine,
    string? EditToken,
    string PageUrl,
    Kingshot_Utils.Security.RecaptchaWidget? Recaptcha,
    string? Notice,
    SignupInput? Form,
    bool LineupPublished
);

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
    TimeProvider time
) : Controller
{
    public const string CookiePrefix = "ks_su_";

    private static readonly string[] Notices =
    [
        "saved",
        "saved-unverified",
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

        var upcoming = await events.UpcomingPageAsync(now, now.AddDays(60), PageRequest.From(page, size), ct);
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
            // A type is listed when it repeats or has an event that has not ended and starts within the next 60 days.
            if (t.Repeat is null && !await HasUpcomingAsync(t.Id, now, ct))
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
                counts.GetValueOrDefault(e.Id),
                e.IsOpen(now) && all[e.TypeId].Enabled
            ))
            .ToList();
    }

    private async Task<bool> HasUpcomingAsync(long typeId, DateTime now, CancellationToken ct) =>
        await events.NextForTypeAsync(typeId, now, ct) is { } next && next.StartsUtc < now.AddDays(60);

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
                SetCookie(ev, edit);
                return LocalRedirect(CookiePath(ev));
            }
            return LocalRedirect(CookiePath(ev) + "?done=bad-link");
        }

        return await PageAsync(ev, type, Request.Cookies[CookieName(ev)], notice, null, ct);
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
        var token = Request.Cookies[CookieName(ev)];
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

        var editing = token is not null && await signups.FindByTokenAsync(ev.Id, token, ct) is not null;
        if (!editing && (await settings.GetAsync(ct)).EventSignupRecaptcha)
        {
            if (!await recaptcha.PassesAsync(Request.Form[RecaptchaValidator.FormField], ClientIp.Of(HttpContext), RecaptchaValidator.ActionSignup, ct))
                return await PageAsync(ev, type, token, "captcha", input, ct);
        }

        var outcome = await signups.SubmitAsync(ev, type, input, editing ? token : null, ct);
        switch (outcome.Result)
        {
            case SignupResult.Saved:
                SetCookie(ev, outcome.Token!);
                return Redirect($"/sign-ups/{ev.Code}?done={(outcome.Verified ? "saved" : "saved-unverified")}");
            case SignupResult.Updated:
                return Redirect($"/sign-ups/{ev.Code}?done=updated");
        }

        var notice = outcome.Result switch
        {
            SignupResult.InvalidId => "invalid-id",
            SignupResult.NotFound => "not-found",
            SignupResult.NotAllowed => "not-allowed",
            SignupResult.Closed => "closed",
            SignupResult.Full => "full",
            SignupResult.AlreadySignedUp => "already",
            _ => "invalid-answer",
        };
        var status = outcome.Result is SignupResult.InvalidId or SignupResult.InvalidAnswer
            ? StatusCodes.Status400BadRequest
            : StatusCodes.Status200OK;
        return await PageAsync(ev, type, token, notice, input, ct, status);
    }

    [HttpPost("{code}/withdraw")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Withdraw(string code, CancellationToken ct)
    {
        if (await LoadAsync(code, ct) is not ({ } ev, { } type))
            return NotFound();
        var token = Request.Cookies[CookieName(ev)];
        switch (await signups.WithdrawAsync(ev, token, ct))
        {
            case SignupResult.Updated:
                Response.Cookies.Delete(CookieName(ev), new CookieOptions { Path = CookiePath(ev) });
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
        var mine = await signups.FindByTokenAsync(ev.Id, token, ct);
        if (mine is not null)
        {
            // Razor antiforgery helpers can replace cache headers while rendering the form.
            Response.OnStarting(() =>
            {
                Response.Headers.CacheControl = "private, no-store";
                return Task.CompletedTask;
            });
        }
        var open = ev.IsOpen(Now) && type.Enabled;
        var siteKey = open && mine is null && (await settings.GetAsync(ct)).EventSignupRecaptcha ? await recaptcha.WidgetAsync(ct) : null;
        if (siteKey is not null)
            SecurityHeaders.AllowRecaptcha(HttpContext);
        Response.StatusCode = status;
        return View(
            "Event",
            new SignupPageVm(
                ev,
                type,
                await signups.CountAsync(ev.Id, ct),
                open,
                mine,
                mine is null ? null : token,
                AbsoluteUrl("/sign-ups/" + ev.Code),
                siteKey,
                notice,
                form,
                ev.LineupPublishedUtc is not null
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

    private static string CookiePath(EventInstance ev) => "/sign-ups/" + ev.Code;

    private void SetCookie(EventInstance ev, string token) =>
        Response.Cookies.Append(
            CookieName(ev),
            token,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Path = CookiePath(ev),
                Expires = new DateTimeOffset(ev.EndsUtc.AddDays(30), TimeSpan.Zero),
                IsEssential = true,
            }
        );

    private string AbsoluteUrl(string path) => $"{Request.Scheme}://{Request.Host}{Request.PathBase}{path}";
}
