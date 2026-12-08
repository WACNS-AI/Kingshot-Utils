using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Events.Controllers;

/// <summary>Owner-only: the event types (names per language, teams, questions, repeat rule). Every POST is audited.</summary>
[Route("admin/event-types")]
[Authorize(Policy = AdminAuth.EventManagerPolicy)]
public sealed partial class AdminEventTypesController(
    EventTypeStore types,
    ISiteSettingsService settings,
    SignupService signups,
    TimeProvider time,
    ILogger<AdminEventTypesController>? logger = null
) : Controller
{
    private static readonly string[] DoneCodes = ["saved", "added", "removed"];
    private static readonly string[] ErrorCodes = ["in-use", "missing"];

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugPattern();

    private async Task<IReadOnlyList<CultureInfo>> CulturesAsync(CancellationToken ct) => SiteCultures.Enabled(await settings.GetAsync(ct));

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, CancellationToken ct) =>
        View(
            new AdminEventTypesVm(
                await types.AllAsync(ct),
                await CulturesAsync(ct),
                DoneCodes.FirstOrDefault(c => c == done),
                ErrorCodes.FirstOrDefault(c => c == error)
            )
        );

    [HttpGet("new")]
    public async Task<IActionResult> New(CancellationToken ct) =>
        View("Edit", new AdminEventTypeEditVm(null, EventTypeForm.New(), await CulturesAsync(ct), []));

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Edit(long id, CancellationToken ct) =>
        await types.GetAsync(id, ct) is { } t
            ? View(new AdminEventTypeEditVm(id, EventTypeForm.From(t), await CulturesAsync(ct), []))
            : NotFound();

    [HttpPost("new")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add([FromForm] EventTypeForm form, CancellationToken ct)
    {
        var cultures = await CulturesAsync(ct);
        if (string.IsNullOrWhiteSpace(form.Slug))
            form.Slug = EventNames.Slug(form.Name.GetValueOrDefault(LocalizedText.Fallback) ?? form.Name.Values.FirstOrDefault() ?? "");
        var (type, errors) = Validate(0, form, cultures);
        if (type is not null && await types.AddAsync(type, ct) is { } id)
            return Redirect($"/admin/event-types?done=added#type-{id.ToString(CultureInfo.InvariantCulture)}");
        if (type is not null)
            errors.Add("SlugTaken");
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View("Edit", new AdminEventTypeEditVm(null, form, cultures, errors));
    }

    [HttpPost("{id:long}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(long id, [FromForm] EventTypeForm form, CancellationToken ct)
    {
        if (await types.GetAsync(id, ct) is null)
            return NotFound();
        var cultures = await CulturesAsync(ct);
        var (type, errors) = Validate(id, form, cultures);
        if (type is not null && await types.SaveAsync(type, ct))
        {
            // A raised cap (or the waitlist switched on, or a type switched back on) frees places now: fill them from the waitlist.
            await signups.SweepAsync(id, ct);
            return Redirect("/admin/event-types?done=saved");
        }

        if (type is not null)
            errors.Add("SlugTaken");
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View("Edit", new AdminEventTypeEditVm(id, form, cultures, errors));
    }

    /// <summary>Shows the next starts of the recurrence typed in the form, without saving anything.</summary>
    [HttpPost("preview")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Preview([FromForm] EventTypeForm form, long? id, CancellationToken ct)
    {
        var errors = new List<string>();
        var rule = RecurrenceForm.Read(form, errors);
        if (errors.Count > 0)
            Response.StatusCode = StatusCodes.Status400BadRequest;
        var preview = rule is null ? null : RecurrenceForm.Preview(rule, time.GetUtcNow().UtcDateTime, logger);
        return View("Edit", new AdminEventTypeEditVm(id, form, await CulturesAsync(ct), errors) { Preview = preview });
    }

    [HttpPost("{id:long}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(long id, CancellationToken ct)
    {
        if (await types.GetAsync(id, ct) is null)
            return Redirect("/admin/event-types?error=missing");
        return Redirect(await types.RemoveAsync(id, ct) ? "/admin/event-types?done=removed" : "/admin/event-types?error=in-use");
    }

    /// <summary>The type the form describes, or the error codes (<c>Admin.EventTypes.Error.{code}</c>).</summary>
    internal static (EventType? Type, List<string> Errors) Validate(long id, EventTypeForm f, IReadOnlyList<CultureInfo> cultures)
    {
        var errors = new List<string>();
        var slug = f.Slug?.Trim().ToLowerInvariant() ?? "";
        if (slug.Length is 0 or > EventTypeStore.MaxSlug || !SlugPattern().IsMatch(slug))
            errors.Add("Slug");

        var names = new Dictionary<string, string>();
        var descriptions = new Dictionary<string, string>();
        foreach (var c in cultures)
        {
            if (f.Name.GetValueOrDefault(c.Name)?.Trim() is { Length: > 0 } n)
                names[c.Name] = n;
            if (f.Description.GetValueOrDefault(c.Name)?.Trim() is { Length: > 0 } d)
                descriptions[c.Name] = d;
        }

        if (names.Count == 0)
            errors.Add("Name");
        if (names.Values.Any(n => n.Length > EventTypeStore.MaxName))
            errors.Add("NameLength");
        if (descriptions.Values.Any(d => d.Length > EventTypeStore.MaxDescription))
            errors.Add("Description");

        static bool In(int? v, int min, int max) => v is { } x && x >= min && x <= max;

        if (!In(f.SortOrder, 0, 10_000))
            errors.Add("Sort");
        if (f.HasTeams && (!In(f.Teams, 1, 20) || !In(f.RowsPerTeam, 1, 20) || !In(f.RowSize, 1, 100)))
            errors.Add("Teams");
        if (!In(f.MaxSignups, 0, 5000))
            errors.Add("Cap");
        if (!In(f.DeadlineMinutes, 0, 60 * 24 * 14))
            errors.Add("Deadline");
        if (!In(f.DurationMinutes, 1, 60 * 24 * 14))
            errors.Add("Duration");
        if (!In(f.WaitlistMax, 0, 500))
            errors.Add("WaitlistMax");
        if (!In(f.TroopTierMax, 1, 30))
            errors.Add("TierMax");
        if (!In(f.TruegoldMax, 1, 30))
            errors.Add("TruegoldMax");

        var repeat = RecurrenceForm.Read(f, errors);

        if (errors.Count > 0)
            return (null, errors);
        return (
            new EventType(
                id,
                slug,
                names,
                descriptions,
                f.Enabled,
                f.SortOrder!.Value,
                f.HasTeams,
                f.HasTeams ? f.Teams!.Value : 1,
                f.HasTeams ? f.RowsPerTeam!.Value : 1,
                f.HasTeams ? f.RowSize!.Value : 5,
                f.MaxSignups!.Value,
                f.DeadlineMinutes!.Value,
                f.DurationMinutes!.Value,
                f.AskAvailability,
                f.AskTroopType,
                f.AskTroopTier,
                f.TroopTierMax!.Value,
                f.AskTruegold,
                f.TruegoldMax!.Value,
                f.AskNote,
                repeat,
                f.WaitlistEnabled,
                f.WaitlistMax!.Value
            ),
            errors
        );
    }
}
