using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Kingshot_Utils.Admin;
using Kingshot_Utils.GameData;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace Kingshot_Utils.Features.AdminData.Controllers;

/// <summary>
/// Admin, Game data: the tables the Advisor and the calculators read. Staff (a manager included) can look at a table, export it and read its history;
/// every change (a row, the source line, an import) is owner-only. The grid, the source form and the import all save through <see cref="GameDataEditor"/>.
/// </summary>
[Route("admin/game-data")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminGameDataController(GameDataStore store, GameDataEditor editor, ISettings settings, IMemoryCache held, TimeProvider clock) : Controller
{
    /// <summary>How long an uploaded file waits for its Apply click. Past this the owner uploads again.</summary>
    private static readonly TimeSpan HoldFor = TimeSpan.FromMinutes(30);

    private sealed record Held(string Slug, string Csv);

    private string Language => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private string? Actor => User.Identity?.Name is { Length: > 0 } name ? (name.Length > 60 ? name[..60] : name) : "owner";

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(new GameDataListVm(await store.ListAsync(ct), Language, await settings.GetAsync(GameDataSettings.StaleAfterDays, ct), Today));

    [HttpGet("{slug}")]
    public async Task<IActionResult> Table(string slug, int? page, string? edit, string? done, CancellationToken ct)
    {
        if (await store.LoadAsync(slug, ct) is not { } table)
            return NotFound();
        GameRow? editing = edit is null ? null : table.Rows.FirstOrDefault(r => string.Equals(r.RowKey, edit, StringComparison.OrdinalIgnoreCase));
        var typed = editing is null ? new Dictionary<string, string?>() : table.Columns.ToDictionary(c => c.Key, c => (string?)GameCells.Format(editing, c.Key));
        return View(await ModelAsync(table, page, editing?.RowKey, typed, [], SourceOf(table), done, ct));
    }

    [HttpGet("{slug}/export.csv")]
    public async Task<IActionResult> Export(string slug, CancellationToken ct)
    {
        if (await store.LoadAsync(slug, ct) is not { } table)
            return NotFound();
        // A byte order mark lets Excel read the file as UTF-8 (Arabic names stay readable).
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(GameCsv.Write(table))).ToArray();
        return File(bytes, "text/csv; charset=utf-8", slug + ".csv");
    }

    [HttpPost("{slug}/source")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSource(string slug, [FromForm] GameSourceEdit form, CancellationToken ct)
    {
        var result = await editor.SaveSourceAsync(slug, form, Actor, ct);
        if (result.Errors.Any(e => e.Code == "NoTable"))
            return NotFound();
        if (result.Ok)
            return RedirectToAction(nameof(Table), new { slug, done = "source" });
        var table = (await store.LoadAsync(slug, ct))!;
        return View("Table", await ModelAsync(table, null, null, new Dictionary<string, string?>(), result.Errors, form, null, ct));
    }

    [HttpPost("{slug}/rows")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveRow(string slug, [FromForm] string? originalKey, [FromForm] string? rowKey, CancellationToken ct)
    {
        var table = await store.LoadAsync(slug, ct);
        if (table is null)
            return NotFound();
        var cells = table.Columns.ToDictionary(c => c.Key, c => (string?)Request.Form["cell:" + c.Key].ToString(), StringComparer.Ordinal);
        var result = await editor.SaveRowAsync(slug, string.IsNullOrWhiteSpace(originalKey) ? null : originalKey, rowKey, cells, Actor, ct);
        if (result.Ok)
            return RedirectToAction(nameof(Table), new { slug, done = originalKey is null or "" ? "added" : "saved" });
        var typed = new Dictionary<string, string?>(cells) { [GameCsv.KeyColumn] = rowKey };
        return View("Table", await ModelAsync(table, null, string.IsNullOrWhiteSpace(originalKey) ? null : originalKey, typed, result.Errors, SourceOf(table), null, ct));
    }

    [HttpPost("{slug}/rows/delete")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteRow(string slug, [FromForm] string rowKey, CancellationToken ct)
    {
        var result = await editor.DeleteRowAsync(slug, rowKey ?? "", Actor, ct);
        if (result.Errors.Any(e => e.Code == "NoTable"))
            return NotFound();
        return RedirectToAction(nameof(Table), new { slug, done = result.Ok ? "deleted" : "missing" });
    }

    [HttpGet("{slug}/import")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    public async Task<IActionResult> Import(string slug, CancellationToken ct) =>
        await store.LoadAsync(slug, ct) is { } table ? View(await ImportModelAsync(table, null, null, null, null, ct)) : NotFound();

    /// <summary>Step 1: read the file, check every row, show the preview. Nothing is saved.</summary>
    [HttpPost("{slug}/import")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    [RequestFormLimits(MultipartBodyLengthLimit = 64L * 1024 * 1024)]
    public async Task<IActionResult> Preview(string slug, IFormFile? file, CancellationToken ct)
    {
        if (await store.LoadAsync(slug, ct) is not { } table)
            return NotFound();
        var maxRows = await settings.GetAsync(GameDataSettings.ImportMaxRows, ct);
        var maxKb = await settings.GetAsync(GameDataSettings.ImportMaxKb, ct);
        if (file is null || file.Length == 0)
            return View("Import", await ImportModelAsync(table, null, null, "NoFile", null, ct));
        if (file.Length > maxKb * 1024L)
            return View("Import", await ImportModelAsync(table, null, null, "TooLarge", null, ct));

        string csv;
        using (var reader = new StreamReader(file.OpenReadStream(), new UTF8Encoding(false), true))
            csv = await reader.ReadToEndAsync(ct);
        var preview = GameImport.Plan(table, csv, maxRows);
        if (preview.Error is not null)
            return View("Import", await ImportModelAsync(table, null, null, preview.Error, preview.ErrorDetail, ct));

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        held.Set(HoldKey(token), new Held(slug, csv), HoldFor);
        return View("Import", await ImportModelAsync(table, preview, token, null, null, ct));
    }

    /// <summary>Step 2: check the held file again against the table as it is now, and save it when every row is valid.</summary>
    [HttpPost("{slug}/import/apply")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Apply(string slug, [FromForm] string? token, CancellationToken ct)
    {
        if (await store.LoadAsync(slug, ct) is not { } table)
            return NotFound();
        if (token is null || !held.TryGetValue(HoldKey(token), out Held? file) || file is null || file.Slug != slug)
            return View("Import", await ImportModelAsync(table, null, null, "Expired", null, ct));

        var preview = await editor.ApplyImportAsync(slug, file.Csv, await settings.GetAsync(GameDataSettings.ImportMaxRows, ct), Actor, ct);
        if (!preview.CanApply)
            return View("Import", await ImportModelAsync(table, preview.Error is null ? preview : null, preview.Error is null ? token : null, preview.Error, preview.ErrorDetail, ct));
        held.Remove(HoldKey(token));
        return RedirectToAction(nameof(Table), new { slug, done = "imported" });
    }

    private static string HoldKey(string token) => "gamedata-import:" + token;

    private static GameSourceEdit SourceOf(GameTable t) => new(t.SourceText, t.SourceUrl, t.CheckedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), t.LicenseNote);

    private async Task<GameImportVm> ImportModelAsync(GameTable table, GameImportPreview? preview, string? token, string? error, string? detail, CancellationToken ct) =>
        new(table, Language, preview, token, error, detail, await settings.GetAsync(GameDataSettings.ImportMaxRows, ct), await settings.GetAsync(GameDataSettings.ImportMaxKb, ct));

    private async Task<GameTableVm> ModelAsync(
        GameTable table, int? page, string? editKey, IReadOnlyDictionary<string, string?> typed, IReadOnlyList<GameCellError> errors, GameSourceEdit source, string? done, CancellationToken ct)
    {
        var size = await settings.GetAsync(GameDataSettings.GridPageRows, ct);
        var request = PageRequest.From(page, size).ClampTo(table.Rows.Count);
        var rows = table.Rows.Skip(request.Offset).Take(request.Size).ToList();
        var stale = await settings.GetAsync(GameDataSettings.StaleAfterDays, ct);
        var status = table.CheckedOn is null ? GameTableStatus.NeverChecked : table.IsStale(Today, stale) ? GameTableStatus.Stale : GameTableStatus.Ok;
        var history = await store.HistoryAsync(table.Id, await settings.GetAsync(GameDataSettings.HistoryShown, ct), ct);
        return new GameTableVm(table, Language, Paged<GameRow>.Of(rows, table.Rows.Count, request), editKey, typed, errors, source, history, status, stale, done);
    }
}
