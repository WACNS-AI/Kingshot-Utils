using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Changelog.Controllers;

/// <summary>
/// The changelog entries: staff may look (a manager is read-only), only the owner changes. Every POST is audited.
/// </summary>
[Route("admin/changelog")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminChangelogController(
    ChangelogService changelog,
    ChangelogStore store,
    ISettings settings,
    ISiteSettingsService site,
    TimeProvider time
) : Controller
{
    private static readonly string[] DoneCodes = ["saved", "published", "removed"];
    private static readonly string[] ErrorCodes = ["missing"];

    private async Task<IReadOnlyList<CultureInfo>> CulturesAsync(CancellationToken ct) => SiteCultures.Enabled(await site.GetAsync(ct));

    private long? UserId => new CurrentVisitor(User).UserId;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? status, string? before, string? after, string? done, string? error, string? warn, CancellationToken ct)
    {
        var cultures = await CulturesAsync(ct);
        ChangelogStatus? filter = Enum.TryParse<ChangelogStatus>(status, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed : null;
        var s = await site.GetAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var page = await store.ListAdminAsync(filter, KeysetRequest.From(before, after, s.AdminListPageSize), now, ct);
        var missing = (warn ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(w => cultures.FirstOrDefault(c => c.Name == w)).OfType<CultureInfo>().ToList();
        return View(
            new AdminChangelogVm(
                page,
                filter,
                cultures,
                now,
                DoneCodes.FirstOrDefault(c => c == done),
                ErrorCodes.FirstOrDefault(c => c == error),
                missing
            )
        );
    }

    [HttpGet("new")]
    public async Task<IActionResult> New(CancellationToken ct)
    {
        var kinds = await settings.GetAsync(ChangelogSettings.Kinds, ct);
        return View("Edit", new AdminChangelogEditVm(null, ChangelogForm.New(kinds[0]), await CulturesAsync(ct), kinds, []));
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Edit(long id, CancellationToken ct) =>
        await store.GetAsync(id, ct) is { } entry
            ? View(new AdminChangelogEditVm(id, ChangelogForm.From(entry), await CulturesAsync(ct), await settings.GetAsync(ChangelogSettings.Kinds, ct), []))
            : NotFound();

    [HttpPost("new")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Add([FromForm] ChangelogForm form, CancellationToken ct) => SaveAsync(null, form, ct);

    [HttpPost("{id:long}")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(long id, [FromForm] ChangelogForm form, CancellationToken ct) =>
        await store.GetAsync(id, ct) is null ? NotFound() : await SaveAsync(id, form, ct);

    [HttpPost("{id:long}/remove")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(long id, CancellationToken ct) =>
        Redirect(await changelog.DeleteAsync(id, ct) ? "/admin/changelog?done=removed" : "/admin/changelog?error=missing");

    private async Task<IActionResult> SaveAsync(long? id, ChangelogForm form, CancellationToken ct)
    {
        var cultures = await CulturesAsync(ct);
        var check = await changelog.CheckAsync(form, cultures, id, UserId, ct);
        if (await changelog.SaveAsync(id, check, ct) is { } saved)
        {
            var done = check.Entry!.IsPublished ? "published" : "saved";
            var warn = saved.MissingLanguages.Count == 0 ? "" : "&warn=" + string.Join(',', saved.MissingLanguages.Select(c => c.Name));
            return Redirect($"/admin/changelog?done={done}{warn}#entry-{saved.Id.ToString(CultureInfo.InvariantCulture)}");
        }

        var errors = check.Errors.Count > 0 ? check.Errors : ["missing"];
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View("Edit", new AdminChangelogEditVm(id, form, cultures, await settings.GetAsync(ChangelogSettings.Kinds, ct), errors));
    }
}
