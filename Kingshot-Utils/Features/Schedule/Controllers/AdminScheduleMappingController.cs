using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Schedule.Controllers;

/// <summary>
/// Owner-only: which of the owner's event types a name from the game's calendar stands for, the names nothing matches yet, and a box that
/// shows which mapping a name would hit. Every POST is audited.
/// </summary>
[Route("admin/schedule-mapping")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminScheduleMappingController(
    ScheduleMappingStore store,
    EventTypeStore types,
    MappingApiEventTypeResolver resolver,
    IScheduleMappingQueue queue,
    ISiteSettingsService site
) : Controller
{
    private static readonly string[] DoneCodes = ["added", "saved", "moved", "removed", "dismissed"];

    [HttpGet("")]
    public async Task<IActionResult> Index(long? edit, string? pattern, string? category, string? done, string? test, string? testCategory, int? page, CancellationToken ct)
    {
        var form = new ScheduleMappingForm();
        long? editing = null;
        if (edit is { } id && await store.GetAsync(id, ct) is { } existing)
        {
            form = ScheduleMappingForm.From(existing);
            editing = id;
        }
        else if (!string.IsNullOrWhiteSpace(pattern))
        {
            // "Add mapping" from the unmapped list: the name is prefilled, an exact match by default.
            form.Pattern = pattern.Trim();
            form.Category = string.IsNullOrWhiteSpace(category) ? null : category.Trim();
        }

        return View(await BuildAsync(editing, form, [], DoneCodes.FirstOrDefault(c => c == done), test, testCategory, page, ct));
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add([FromForm] ScheduleMappingForm form, CancellationToken ct)
    {
        var (mapping, errors) = await ValidateAsync(0, form, ct);
        if (mapping is not null && await store.AddAsync(mapping, ct) is not null)
        {
            resolver.Invalidate();
            return Redirect("/admin/schedule-mapping?done=added");
        }

        if (mapping is not null)
            errors.Add("Type");
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View("Index", await BuildAsync(null, form, errors, null, null, null, null, ct));
    }

    [HttpPost("{id:long}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(long id, [FromForm] ScheduleMappingForm form, CancellationToken ct)
    {
        if (await store.GetAsync(id, ct) is not { } current)
            return NotFound();
        var (mapping, errors) = await ValidateAsync(id, form, ct);
        if (mapping is not null && await store.UpdateAsync(mapping with { SortOrder = current.SortOrder }, ct))
        {
            resolver.Invalidate();
            return Redirect("/admin/schedule-mapping?done=saved");
        }

        if (mapping is not null)
            errors.Add("Type");
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View("Index", await BuildAsync(id, form, errors, null, null, null, null, ct));
    }

    [HttpPost("{id:long}/move")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Move(long id, [FromForm] string? direction, CancellationToken ct)
    {
        if (direction is not ("up" or "down"))
            return BadRequest();
        if (await store.MoveAsync(id, direction == "up" ? -1 : 1, ct))
            resolver.Invalidate();
        return Redirect("/admin/schedule-mapping?done=moved");
    }

    [HttpPost("{id:long}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(long id, CancellationToken ct)
    {
        if (await store.DeleteAsync(id, ct))
            resolver.Invalidate();
        return Redirect("/admin/schedule-mapping?done=removed");
    }

    /// <summary>Hides an API name from the unmapped list: the owner decided it needs no mapping.</summary>
    [HttpPost("unmapped/dismiss")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Dismiss([FromForm] string? nameKey, [FromForm] int kid, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(nameKey))
            await store.DismissAsync(nameKey, kid, true, ct);
        return Redirect("/admin/schedule-mapping?done=dismissed");
    }

    private async Task<AdminScheduleMappingVm> BuildAsync(
        long? editing,
        ScheduleMappingForm form,
        IReadOnlyList<string> errors,
        string? done,
        string? test,
        string? testCategory,
        int? page,
        CancellationToken ct
    )
    {
        var mappings = await store.AllAsync(ct);
        var size = (await site.GetAsync(ct)).AdminListPageSize;
        var unmapped = await queue.ListUnmappedAsync(PageRequest.From(page, size), ct);
        MappingTestResult? result = null;
        if (!string.IsNullOrWhiteSpace(test))
        {
            var nameKey = ScheduleKeys.NormalizeName(test);
            var category = string.IsNullOrWhiteSpace(testCategory) ? null : testCategory.Trim();
            result = new MappingTestResult(test.Trim(), category, MappingMatcher.First(mappings, nameKey, category));
        }

        return new AdminScheduleMappingVm(mappings, await types.AllAsync(ct), unmapped, editing, form, errors, done, result);
    }

    /// <summary>The mapping the form describes, or the error codes.</summary>
    private async Task<(ScheduleMapping? Mapping, List<string> Errors)> ValidateAsync(long id, ScheduleMappingForm f, CancellationToken ct)
    {
        var errors = new List<string>();
        var kind = ScheduleMappingForm.ParseKind(f.MatchKind);
        if (kind is null)
            errors.Add("Kind");
        else if (MappingMatcher.ValidatePattern(kind.Value, f.Pattern) is { } patternError)
            errors.Add(patternError);
        if (f.Category?.Trim().Length > MappingMatcher.MaxCategory)
            errors.Add("Category");
        if (f.EventTypeId is not { } typeId || await types.GetAsync(typeId, ct) is null)
            errors.Add("Type");
        if (f.LeadMinutes is { } lead && lead is < 1 or > 1440)
            errors.Add("Lead");
        if (errors.Count > 0)
            return (null, errors);
        return (new ScheduleMapping(id, kind!.Value, f.Pattern!.Trim(), f.Category, f.EventTypeId!.Value, f.CreateEvent, f.CreateHunt, f.LeadMinutes, f.Enabled, 0), errors);
    }
}
