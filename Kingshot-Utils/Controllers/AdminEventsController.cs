using System.Globalization;
using System.Text;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Events;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>The event settings as typed in admin.</summary>
public sealed class EventSettingsForm
{
    public GiftRedeemAudience WhoMay { get; set; }
    public string? AllianceTags { get; set; }
    public int? CreateAheadHours { get; set; }
    public int? ReminderMinutes { get; set; }
    public int? CalendarDays { get; set; }
    public string? DailyReset { get; set; }
    public bool Recaptcha { get; set; }
    public string? Intro { get; set; }
    public int? ReliabilityMinEvents { get; set; }

    public static EventSettingsForm From(SiteSettings s) =>
        new()
        {
            WhoMay = s.EventSignupWhoMay,
            AllianceTags = string.Join(", ", s.EventAllianceTags),
            CreateAheadHours = s.EventCreateAheadHours,
            ReminderMinutes = s.EventReminderMinutes,
            CalendarDays = s.EventCalendarDays,
            DailyReset = s.GameDailyResetUtc,
            Recaptcha = s.EventSignupRecaptcha,
            Intro = s.EventSignupsIntro,
            ReliabilityMinEvents = s.EventReliabilityMinEvents,
        };
}

/// <summary>One event in the owner's list.</summary>
public sealed record AdminEventRow(EventInstance Event, EventType? Type, long Count);

public sealed record AdminEventsVm(
    EventSettingsForm Form,
    IReadOnlyList<EventType> Types,
    IReadOnlyList<AdminEventRow> Events,
    IReadOnlyList<string> Errors,
    string? Done
);

/// <param name="Reliability">Joined / no-show counts per governor ID, only for members at or above the owner's threshold.</param>
public sealed record AdminEventVm(
    EventInstance Event,
    EventType Type,
    IReadOnlyList<Signup> Signups,
    int[] Heatmap,
    IReadOnlyList<TierGridRow> TierGrid,
    string ChatSummary,
    string PageUrl,
    IReadOnlyDictionary<string, Reliability> Reliability,
    IReadOnlyList<string> Errors,
    string? Done,
    LineupVm? Lineup = null
);

public sealed record AdminSignupEditVm(EventInstance Event, EventType Type, Signup Signup, bool Invalid);

/// <summary>
/// The owner's events: settings, creating events, and one event's sign-ups (edit, CSV, chat summary, heatmap, tier
/// grid, attendance). Behind <see cref="AdminAuth.EventManagerPolicy"/>; every POST is audited by the global filter.
/// </summary>
[Route("admin/events")]
[Authorize(Policy = AdminAuth.EventManagerPolicy)]
public sealed class AdminEventsController(
    EventStore events,
    EventTypeStore types,
    SignupService signups,
    LineupService lineups,
    ISiteSettingsService settings,
    Microsoft.Extensions.Localization.IStringLocalizer<SharedResource> l,
    TimeProvider time
) : Controller
{
    public const int MaxIntro = 500;
    public const int ListShown = 50;

    private static readonly string[] DoneCodes =
    [
        "saved",
        "created",
        "added",
        "removed",
        "updated",
        "cancelled",
        "uncancelled",
        "closed",
        "reopened",
        "note",
        "attendance",
        "lineup-suggested",
        "lineup-moved",
        "lineup-published",
        "lineup-unpublished",
    ];

    private static readonly string[] ErrorCodes =
    [
        "missing",
        "type",
        "start",
        "duplicate",
        "invalid-id",
        "not-found",
        "already",
        "invalid-answer",
        "note",
        "lineup-no-teams",
        "lineup-move",
    ];

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, CancellationToken ct) =>
        View(
            await ListAsync(
                EventSettingsForm.From(await settings.GetAsync(ct)),
                ErrorCodes.Where(c => c == error).ToList(),
                DoneCodes.FirstOrDefault(c => c == done),
                ct
            )
        );

    private async Task<AdminEventsVm> ListAsync(EventSettingsForm form, IReadOnlyList<string> errors, string? done, CancellationToken ct)
    {
        var all = await types.AllAsync(ct);
        var byId = all.ToDictionary(t => t.Id);
        var list = await events.RecentAsync(Now.AddDays(-30), ListShown, ct);
        var counts = await signups.CountsAsync(list.Select(e => e.Id), ct);
        return new AdminEventsVm(
            form,
            all,
            list.Select(e => new AdminEventRow(e, byId.GetValueOrDefault(e.TypeId), counts.GetValueOrDefault(e.Id))).ToList(),
            errors,
            done
        );
    }

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] EventSettingsForm form, CancellationToken ct)
    {
        var current = await settings.GetAsync(ct);
        var errors = new List<string>();
        if (!Enum.IsDefined(form.WhoMay))
            errors.Add("WhoMay");
        var tags = (form.AllianceTags ?? "")
            .Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (tags.Count > 20 || tags.Any(t => t.Length > 16))
            errors.Add("Tags");
        if (form.CreateAheadHours is not (>= 1 and <= 1440))
            errors.Add("Ahead");
        if (form.ReminderMinutes is not (>= 1 and <= 1440))
            errors.Add("Reminder");
        if (form.CalendarDays is not (>= 1 and <= 60))
            errors.Add("Days");
        if (GameCalendarService.ParseTimeOfDay(form.DailyReset) is null)
            errors.Add("Reset");
        var intro = string.IsNullOrWhiteSpace(form.Intro) ? null : form.Intro.Trim();
        if (intro is { Length: > MaxIntro })
            errors.Add("Intro");
        if (form.ReliabilityMinEvents is not (>= 1 and <= 100))
            errors.Add("Reliability");

        if (errors.Count > 0)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View("Index", await ListAsync(form, errors, null, ct));
        }

        await settings.SaveAsync(
            current with
            {
                EventSignupWhoMay = form.WhoMay,
                EventAllianceTags = tags,
                EventCreateAheadHours = form.CreateAheadHours!.Value,
                EventReminderMinutes = form.ReminderMinutes!.Value,
                EventCalendarDays = form.CalendarDays!.Value,
                GameDailyResetUtc = GameCalendarService
                    .ParseTimeOfDay(form.DailyReset)!
                    .Value.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
                EventSignupRecaptcha = form.Recaptcha,
                EventSignupsIntro = intro,
                EventReliabilityMinEvents = form.ReliabilityMinEvents!.Value,
            },
            ct
        );
        return Redirect("/admin/events?done=saved");
    }

    /// <summary>Creates an event of a type. The start is typed as UTC (<c>datetime-local</c>, yyyy-MM-ddTHH:mm).</summary>
    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        [FromForm] long typeId,
        [FromForm] string? starts,
        [FromForm] string? note,
        CancellationToken ct
    )
    {
        if (await types.GetAsync(typeId, ct) is not { } type)
            return Redirect("/admin/events?error=type");
        if (
            !DateTime.TryParseExact(
                starts?.Trim(),
                ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var start
            )
        )
            return Redirect("/admin/events?error=start");
        if (note is { Length: > EventStore.MaxNote })
            return Redirect("/admin/events?error=note");
        var created = await events.CreateAsync(type, DateTime.SpecifyKind(start, DateTimeKind.Utc), note, false, ct);
        return Redirect(
            created is null
                ? "/admin/events?error=duplicate"
                : $"/admin/events/{created.Id.ToString(CultureInfo.InvariantCulture)}?done=created"
        );
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Event(long id, string? done, string? error, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is not ({ } ev, { } type))
            return NotFound();
        return View(
            await EventPageAsync(ev, type, ErrorCodes.Where(c => c == error).ToList(), DoneCodes.FirstOrDefault(c => c == done), ct)
        );
    }

    private async Task<AdminEventVm> EventPageAsync(
        EventInstance ev,
        EventType type,
        IReadOnlyList<string> errors,
        string? done,
        CancellationToken ct
    )
    {
        var s = await settings.GetAsync(ct);
        var list = await signups.ListAsync(ev.Id, ct);
        var culture = CultureInfo.CurrentUICulture;
        var url = AbsoluteUrl("/sign-ups/" + ev.Code);
        var summary = SignupReports.ChatSummary(
            type.Name(culture),
            ev.StartsUtc,
            l["Signups.Count", list.Count.ToString(CultureInfo.InvariantCulture)].Value,
            list,
            l["Signups.NoName"].Value,
            url
        );
        var min = Math.Max(1, s.EventReliabilityMinEvents);
        var reliability = (await signups.ReliabilityAsync(list.Select(x => x.GovernorId), ct))
            .Where(kv => kv.Value.Marked >= min)
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        return new AdminEventVm(
            ev,
            type,
            list,
            SignupReports.Heatmap(list),
            SignupReports.TierGrid(list, type.TroopTierMax),
            summary,
            url,
            reliability,
            errors,
            done,
            type.HasTeams ? LineupVm.Arrange(type, list, await lineups.GetAsync(ev.Id, ct)) : null
        );
    }

    [HttpGet("{id:long}/signups.csv")]
    public async Task<IActionResult> Csv(long id, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is not ({ } ev, { } type))
            return NotFound();
        string[] header =
        [
            "governor_id",
            "name",
            "alliance",
            "kingdom",
            "power",
            "verified",
            "hours_utc",
            "troop_type",
            "troop_tier",
            "truegold",
            "note",
            "attendance",
            "signed_up_utc",
        ];
        var csv = SignupReports.Csv(await signups.ListAsync(ev.Id, ct), header);
        var name = $"{type.Slug}-{ev.StartsUtc.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture)}.csv";
        // A byte-order mark so spreadsheet apps read Arabic names as UTF-8.
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", name);
    }

    [HttpPost("{id:long}/signups")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSignup(long id, [FromForm] string? governorId, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is not ({ } ev, { } type))
            return NotFound();
        var outcome = await signups.AddByOwnerAsync(ev, type, new SignupInput(governorId, null, null, null, null, null), ct);
        return Back(
            id,
            outcome.Result switch
            {
                SignupResult.Saved => "done=added",
                SignupResult.InvalidId => "error=invalid-id",
                SignupResult.NotFound => "error=not-found",
                SignupResult.AlreadySignedUp => "error=already",
                _ => "error=invalid-answer",
            }
        );
    }

    [HttpGet("{id:long}/signups/{signupId:long}")]
    public async Task<IActionResult> EditSignup(long id, long signupId, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is not ({ } ev, { } type) || await signups.GetAsync(signupId, ct) is not { } s || s.EventId != ev.Id)
            return NotFound();
        return View(new AdminSignupEditVm(ev, type, s, false));
    }

    [HttpPost("{id:long}/signups/{signupId:long}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSignup(
        long id,
        long signupId,
        [FromForm] int[]? hours,
        [FromForm] string? troopType,
        [FromForm] int? troopTier,
        [FromForm] int? truegold,
        [FromForm] string? note,
        CancellationToken ct
    )
    {
        if (await LoadAsync(id, ct) is not ({ } ev, { } type) || await signups.GetAsync(signupId, ct) is not { } s || s.EventId != ev.Id)
            return NotFound();
        var result = await signups.UpdateByOwnerAsync(s, type, new SignupInput(null, hours, troopType, troopTier, truegold, note), ct);
        if (result == SignupResult.Updated)
            return Back(id, "done=updated");
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View("EditSignup", new AdminSignupEditVm(ev, type, s, true));
    }

    [HttpPost("{id:long}/signups/{signupId:long}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveSignup(long id, long signupId, CancellationToken ct)
    {
        if (await signups.GetAsync(signupId, ct) is not { } s || s.EventId != id)
            return Back(id, "error=missing");
        await signups.RemoveAsync(signupId, ct);
        return Back(id, "done=removed");
    }

    [HttpPost("{id:long}/signups/{signupId:long}/attendance")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Attendance(long id, long signupId, [FromForm] string? attendance, CancellationToken ct)
    {
        if (await signups.GetAsync(signupId, ct) is not { } s || s.EventId != id)
            return Back(id, "error=missing");
        var value = attendance is SignupService.Joined or SignupService.NoShow ? attendance : null;
        await signups.SetAttendanceAsync(signupId, value, ct);
        return Back(id, "done=attendance", "#signups");
    }

    [HttpPost("{id:long}/note")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Note(long id, [FromForm] string? note, CancellationToken ct)
    {
        if (note is { Length: > EventStore.MaxNote })
            return Back(id, "error=note");
        return Back(id, await events.SetNoteAsync(id, note, ct) ? "done=note" : "error=missing");
    }

    [HttpPost("{id:long}/state/{change}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> State(long id, string change, CancellationToken ct)
    {
        var (ok, done) = change switch
        {
            "cancel" => (await events.SetCancelledAsync(id, true, ct), "cancelled"),
            "uncancel" => (await events.SetCancelledAsync(id, false, ct), "uncancelled"),
            "close" => (await events.SetClosedAsync(id, true, ct), "closed"),
            "reopen" => (await events.SetClosedAsync(id, false, ct), "reopened"),
            _ => (false, ""),
        };
        if (done == "")
            return NotFound();
        return Back(id, ok ? "done=" + done : "error=missing");
    }

    [HttpPost("{id:long}/lineup/suggest")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SuggestLineup(long id, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is not ({ } ev, { } type))
            return NotFound();
        return Back(id, await lineups.SuggestAsync(ev, type, ct) ? "done=lineup-suggested" : "error=lineup-no-teams", "#lineup");
    }

    /// <summary>Moves one player. <paramref name="place"/> is "bench", "captain-{team}" or "{team}-{row}".</summary>
    [HttpPost("{id:long}/lineup/move")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveInLineup(long id, [FromForm] string? governorId, [FromForm] string? place, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is not ({ } ev, { } type))
            return NotFound();
        if (governorId is null || !TryParsePlace(place, out var team, out var row, out var captain))
            return Back(id, "error=lineup-move", "#lineup");
        var ok = await lineups.MoveAsync(ev, type, governorId, team, row, captain, ct);
        return Back(id, ok ? "done=lineup-moved" : "error=lineup-move", "#lineup");
    }

    [HttpPost("{id:long}/lineup/{change}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PublishLineup(long id, string change, CancellationToken ct)
    {
        if (await LoadAsync(id, ct) is not ({ } ev, { } type))
            return NotFound();
        if (change is not ("publish" or "unpublish"))
            return NotFound();
        if (!type.HasTeams)
            return Back(id, "error=lineup-no-teams");
        await lineups.SetPublishedAsync(ev, change == "publish", ct);
        return Back(id, change == "publish" ? "done=lineup-published" : "done=lineup-unpublished", "#lineup");
    }

    internal static bool TryParsePlace(string? place, out int team, out int row, out bool captain)
    {
        (team, row, captain) = (0, 0, false);
        if (place == "bench")
            return true;
        if (place?.StartsWith("captain-", StringComparison.Ordinal) == true)
        {
            captain = true;
            return int.TryParse(place["captain-".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out team) && team > 0;
        }

        var parts = place?.Split('-') ?? [];
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out team)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out row)
            && team > 0
            && row > 0;
    }

    internal async Task<(EventInstance, EventType)?> LoadAsync(long id, CancellationToken ct)
    {
        if (await events.GetAsync(id, ct) is not { } ev || await types.GetAsync(ev.TypeId, ct) is not { } type)
            return null;
        return (ev, type);
    }

    internal RedirectResult Back(long id, string query, string anchor = "") =>
        Redirect($"/admin/events/{id.ToString(CultureInfo.InvariantCulture)}?{query}{anchor}");

    private string AbsoluteUrl(string path) => $"{Request.Scheme}://{Request.Host}{Request.PathBase}{path}";
}
