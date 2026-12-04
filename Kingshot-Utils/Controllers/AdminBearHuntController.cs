using System.Globalization;
using System.Text;
using Kingshot_Utils.Admin;
using Kingshot_Utils.BearHunt;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>Every Bear Hunt setting as typed on Admin → Bear Hunt.</summary>
public sealed class BearHuntSettingsForm
{
    public int? BearHuntRecentHunts { get; set; }
    public int? BearHuntTopCount { get; set; }
    public int? BearHuntMinHunts { get; set; }
    public int? BearHuntFrontRows { get; set; }
    public int? BearHuntUnreliableBelowPercent { get; set; }
    public int? BearHuntPromotionAttendancePercent { get; set; }
    public int? BearHuntPromotionGrowthPercent { get; set; }
    public int? BearHuntImportMaxRows { get; set; }
    public int? BearHuntImportMaxKb { get; set; }
    public string? BearHuntIntro { get; set; }

    public static BearHuntSettingsForm From(SiteSettings s) =>
        new()
        {
            BearHuntRecentHunts = s.BearHuntRecentHunts,
            BearHuntTopCount = s.BearHuntTopCount,
            BearHuntMinHunts = s.BearHuntMinHunts,
            BearHuntFrontRows = s.BearHuntFrontRows,
            BearHuntUnreliableBelowPercent = s.BearHuntUnreliableBelowPercent,
            BearHuntPromotionAttendancePercent = s.BearHuntPromotionAttendancePercent,
            BearHuntPromotionGrowthPercent = s.BearHuntPromotionGrowthPercent,
            BearHuntImportMaxRows = s.BearHuntImportMaxRows,
            BearHuntImportMaxKb = s.BearHuntImportMaxKb,
            BearHuntIntro = s.BearHuntIntro,
        };

    /// <summary>Field name → (min, max) for every number on the form.</summary>
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Ranges = new Dictionary<string, (int, int)>
    {
        [nameof(BearHuntRecentHunts)] = (1, 100),
        [nameof(BearHuntTopCount)] = (1, 100),
        [nameof(BearHuntMinHunts)] = (1, 50),
        [nameof(BearHuntFrontRows)] = (1, 20),
        [nameof(BearHuntUnreliableBelowPercent)] = (0, 100),
        [nameof(BearHuntPromotionAttendancePercent)] = (0, 100),
        [nameof(BearHuntPromotionGrowthPercent)] = (0, 1000),
        [nameof(BearHuntImportMaxRows)] = (10, 5000),
        [nameof(BearHuntImportMaxKb)] = (16, 10240),
    };

    public int? Value(string name) => (int?)typeof(BearHuntSettingsForm).GetProperty(name)!.GetValue(this);
}

/// <summary>One line of the hunt page's results form.</summary>
public sealed class EntryForm
{
    public long Id { get; set; }
    public bool Expected { get; set; }

    /// <summary>"yes", "no" or empty (not marked).</summary>
    public string? Joined { get; set; }

    public string? Damage { get; set; }
    public string? Rank { get; set; }
    public string? Row { get; set; }
}

/// <summary>An event the owner can start a hunt from.</summary>
public sealed record HuntSourceEvent(EventInstance Event, string TypeName, long Signups);

public sealed record AdminBearHuntVm(
    BearHuntSettingsForm Form,
    IReadOnlyList<HuntSummary> Hunts,
    IReadOnlyList<HuntSourceEvent> Events,
    IReadOnlyList<string> Errors,
    string? Done
);

public sealed record AdminHuntVm(
    Hunt Hunt,
    HuntSummary Summary,
    IReadOnlyList<HuntEntry> Entries,
    string? EventName,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> BadLines,
    string? Done
);

/// <param name="Data">The parsed grid as CSV, carried by the preview form so the file is not uploaded again.</param>
public sealed record AdminImportVm(
    Hunt Hunt,
    string? Data,
    IReadOnlyList<string> Columns,
    ImportMapping? Mapping,
    IReadOnlyList<ImportRow> Rows,
    string? Error
);

/// <summary>
/// The owner's Bear Hunt pages: settings, hunts, results (typed or imported with a preview). Behind
/// <see cref="AdminAuth.BearHuntManagerPolicy"/>; every POST is audited by the global filter.
/// </summary>
[Route("admin/bear-hunt")]
[Authorize(Policy = AdminAuth.BearHuntManagerPolicy)]
public sealed class AdminBearHuntController(
    BearHuntStore hunts,
    EventStore events,
    EventTypeStore types,
    SignupService signups,
    ISiteSettingsService settings,
    TimeProvider time
) : Controller
{
    public const int ListShown = 50;
    public const int PreviewShown = 100;

    private static readonly string[] DoneCodes =
    [
        "saved",
        "created",
        "copied",
        "imported",
        "updated",
        "added",
        "removed",
        "deleted",
        "details",
    ];
    private static readonly string[] ErrorCodes = ["time", "trap", "note", "event", "no-previous", "missing", "add", "numbers", "Intro"];

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------ list and settings --

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, CancellationToken ct) =>
        View(
            await ListAsync(
                BearHuntSettingsForm.From(await settings.GetAsync(ct)),
                ErrorCodes.Where(c => c == error).ToList(),
                DoneCodes.FirstOrDefault(c => c == done),
                ct
            )
        );

    private async Task<AdminBearHuntVm> ListAsync(
        BearHuntSettingsForm form,
        IReadOnlyList<string> errors,
        string? done,
        CancellationToken ct
    )
    {
        var list = await hunts.RecentAsync(ListShown, ct);
        var entries = await hunts.EntriesForAsync(list.Select(h => h.Id), ct);
        var recent = (await events.RecentAsync(Now.AddDays(-30), ListShown, ct))
            .Where(e => !e.Cancelled && e.StartsUtc <= Now.AddDays(7))
            .ToList();
        var byType = (await types.AllAsync(ct)).ToDictionary(t => t.Id);
        var counts = await signups.CountsAsync(recent.Select(e => e.Id), ct);
        var culture = CultureInfo.CurrentUICulture;
        var sources = recent
            .Select(e => new HuntSourceEvent(
                e,
                byType.TryGetValue(e.TypeId, out var t) ? t.Name(culture) : "—",
                counts.GetValueOrDefault(e.Id)
            ))
            // Bear Hunt events first: that is what a hunt usually starts from.
            .OrderByDescending(e => byType.TryGetValue(e.Event.TypeId, out var t) && t.Slug == "bear-hunt")
            .ThenByDescending(e => e.Event.StartsUtc)
            .ToList();
        return new AdminBearHuntVm(form, list.Select(h => BearHuntStats.Summarize(h, entries)).ToList(), sources, errors, done);
    }

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    public async Task<IActionResult> Save([FromForm] BearHuntSettingsForm form, CancellationToken ct)
    {
        var errors = BearHuntSettingsForm
            .Ranges.Where(r => form.Value(r.Key) is not { } v || v < r.Value.Min || v > r.Value.Max)
            .Select(r => r.Key)
            .ToList();
        var intro = string.IsNullOrWhiteSpace(form.BearHuntIntro) ? null : form.BearHuntIntro.Trim();
        if (intro is { Length: > BearHuntStore.MaxNote })
            errors.Add("Intro");
        if (errors.Count > 0)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View("Index", await ListAsync(form, errors, null, ct));
        }

        var current = await settings.GetAsync(ct);
        await settings.SaveAsync(
            current with
            {
                BearHuntRecentHunts = form.BearHuntRecentHunts!.Value,
                BearHuntTopCount = form.BearHuntTopCount!.Value,
                BearHuntMinHunts = form.BearHuntMinHunts!.Value,
                BearHuntFrontRows = form.BearHuntFrontRows!.Value,
                BearHuntUnreliableBelowPercent = form.BearHuntUnreliableBelowPercent!.Value,
                BearHuntPromotionAttendancePercent = form.BearHuntPromotionAttendancePercent!.Value,
                BearHuntPromotionGrowthPercent = form.BearHuntPromotionGrowthPercent!.Value,
                BearHuntImportMaxRows = form.BearHuntImportMaxRows!.Value,
                BearHuntImportMaxKb = form.BearHuntImportMaxKb!.Value,
                BearHuntIntro = intro,
            },
            ct
        );
        return Redirect("/admin/bear-hunt?done=saved");
    }

    // ------------------------------------------------------------------ hunts --

    /// <summary>
    /// Creates a hunt. <paramref name="source"/>: "empty", "previous" (copy the last roster), "alliance" (the stored home
    /// alliance members) or "event" (that event's sign-ups; the hunt time defaults to the event's start).
    /// </summary>
    [HttpPost("")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        [FromForm] string? huntUtc,
        [FromForm] int? trap,
        [FromForm] string? note,
        [FromForm] string? source,
        [FromForm] long? eventId,
        CancellationToken ct
    )
    {
        EventInstance? ev = null;
        if (source == "event" && (eventId is not { } eid || (ev = await events.GetAsync(eid, ct)) is null))
            return Redirect("/admin/bear-hunt?error=event");
        DateTime at;
        if (string.IsNullOrWhiteSpace(huntUtc) && ev is not null)
            at = ev.StartsUtc;
        else if (ParseUtc(huntUtc) is { } parsed)
            at = parsed;
        else
            return Redirect("/admin/bear-hunt?error=time");
        if (trap is not null and not (>= 1 and <= 99))
            return Redirect("/admin/bear-hunt?error=trap");
        if (note is { Length: > BearHuntStore.MaxNote })
            return Redirect("/admin/bear-hunt?error=note");

        var hunt = await hunts.CreateAsync(at, trap, note, ev?.Id, ct);
        var done = "created";
        switch (source)
        {
            case "event":
                await hunts.FromSignupsAsync(hunt.Id, await signups.ListAsync(ev!.Id, ct), ct);
                break;
            case "previous":
                if (await hunts.CopyPreviousAsync(hunt, ct) is null)
                    return Back(hunt.Id, "error=no-previous");
                done = "copied";
                break;
            case "alliance":
                await hunts.AddHomeAllianceAsync(hunt.Id, await settings.GetAsync(ct), ct);
                break;
        }

        return Back(hunt.Id, "done=" + done);
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Hunt(long id, string? done, string? error, CancellationToken ct)
    {
        if (await hunts.GetAsync(id, ct) is not { } hunt)
            return NotFound();
        return View(
            await HuntPageAsync(hunt, ErrorCodes.Where(c => c == error).ToList(), [], DoneCodes.FirstOrDefault(c => c == done), ct)
        );
    }

    private async Task<AdminHuntVm> HuntPageAsync(
        Hunt hunt,
        IReadOnlyList<string> errors,
        IReadOnlyList<string> badLines,
        string? done,
        CancellationToken ct
    )
    {
        var entries = await hunts.EntriesAsync(hunt.Id, ct);
        string? eventName = null;
        if (hunt.EventId is { } eid && await events.GetAsync(eid, ct) is { } ev && await types.GetAsync(ev.TypeId, ct) is { } type)
            eventName = type.Name(CultureInfo.CurrentUICulture);
        return new AdminHuntVm(hunt, BearHuntStats.Summarize(hunt, entries), entries, eventName, errors, badLines, done);
    }

    [HttpPost("{id:long}/details")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Details(
        long id,
        [FromForm] string? huntUtc,
        [FromForm] int? trap,
        [FromForm] string? note,
        CancellationToken ct
    )
    {
        if (ParseUtc(huntUtc) is not { } at)
            return Back(id, "error=time");
        if (trap is not null and not (>= 1 and <= 99))
            return Back(id, "error=trap");
        if (note is { Length: > BearHuntStore.MaxNote })
            return Back(id, "error=note");
        return Back(id, await hunts.UpdateAsync(id, at, trap, note, ct) ? "done=details" : "error=missing");
    }

    [HttpPost("{id:long}/entries")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveEntries(long id, [FromForm] List<EntryForm>? e, CancellationToken ct)
    {
        if (await hunts.GetAsync(id, ct) is not { } hunt)
            return NotFound();
        var current = (await hunts.EntriesAsync(id, ct)).ToDictionary(x => x.Id);
        var edits = new List<EntryEdit>();
        var bad = new List<string>();
        foreach (var f in e ?? [])
        {
            if (!current.TryGetValue(f.Id, out var line))
                continue;
            var damage = BearHuntImport.ParseAmount(f.Damage);
            var rank = Small(f.Rank);
            var row = Small(f.Row);
            if (
                (!string.IsNullOrWhiteSpace(f.Damage) && damage is null)
                || (!string.IsNullOrWhiteSpace(f.Rank) && rank is null)
                || (!string.IsNullOrWhiteSpace(f.Row) && row is null)
            )
            {
                bad.Add(line.Name ?? line.GovernorId ?? line.PlayerKey);
                continue;
            }

            bool? joined = f.Joined switch
            {
                "yes" => true,
                "no" => false,
                _ => null,
            };
            edits.Add(new EntryEdit(f.Id, f.Expected, joined, damage, rank, row));
        }

        if (bad.Count > 0)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View("Hunt", await HuntPageAsync(hunt, ["numbers"], bad, null, ct));
        }

        await hunts.SaveEntriesAsync(hunt, edits, ct);
        return Back(id, "done=updated", "#results");
    }

    [HttpPost("{id:long}/add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(long id, [FromForm] string? name, [FromForm] string? governorId, CancellationToken ct)
    {
        if (await hunts.GetAsync(id, ct) is null)
            return NotFound();
        if (governorId is { Length: > 0 } g && (g.Trim().Length > 20 || !g.Trim().All(char.IsAsciiDigit)))
            return Back(id, "error=add", "#results");
        var ok = await hunts.AddAsync(id, name, governorId, await settings.GetAsync(ct), ct);
        return Back(id, ok ? "done=added" : "error=add", "#results");
    }

    [HttpPost("{id:long}/add-alliance")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddAlliance(long id, CancellationToken ct)
    {
        if (await hunts.GetAsync(id, ct) is null)
            return NotFound();
        await hunts.AddHomeAllianceAsync(id, await settings.GetAsync(ct), ct);
        return Back(id, "done=added", "#results");
    }

    [HttpPost("{id:long}/entries/{entryId:long}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveEntry(long id, long entryId, CancellationToken ct) =>
        Back(id, await hunts.RemoveEntryAsync(id, entryId, ct) ? "done=removed" : "error=missing", "#results");

    [HttpPost("{id:long}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        await hunts.DeleteAsync(id, ct);
        return Redirect("/admin/bear-hunt?done=deleted");
    }

    // ------------------------------------------------------------------ import --

    [HttpGet("{id:long}/import")]
    public async Task<IActionResult> Import(long id, CancellationToken ct) =>
        await hunts.GetAsync(id, ct) is { } hunt ? View(new AdminImportVm(hunt, null, [], null, [], null)) : NotFound();

    /// <summary>Reads an uploaded file (.csv, .tsv, .txt, .xlsx) or pasted cells and shows the column mapping and a preview.</summary>
    [HttpPost("{id:long}/import")]
    [ValidateAntiForgeryToken]
    [RequestDeadline(DeadlineKind.Long)]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> Upload(long id, IFormFile? file, [FromForm] string? text, CancellationToken ct)
    {
        if (await hunts.GetAsync(id, ct) is not { } hunt)
            return NotFound();
        var s = await settings.GetAsync(ct);
        IReadOnlyList<string[]> grid;
        try
        {
            if (file is { Length: > 0 })
            {
                if (file.Length > s.BearHuntImportMaxKb * 1024L)
                    throw new BearHuntImportException("TooLarge");
                var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
                await using var stream = file.OpenReadStream();
                if (ext == ".xls")
                    throw new BearHuntImportException("Xls");
                if (ext == ".xlsx")
                {
                    using var buffer = new MemoryStream();
                    await stream.CopyToAsync(buffer, ct);
                    buffer.Position = 0;
                    grid = BearHuntImport.ParseXlsx(buffer, s.BearHuntImportMaxRows + 1);
                }
                else
                {
                    using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    grid = BearHuntImport.ParseText(await reader.ReadToEndAsync(ct), s.BearHuntImportMaxRows + 1);
                }
            }
            else if (!string.IsNullOrWhiteSpace(text))
            {
                if (Encoding.UTF8.GetByteCount(text) > s.BearHuntImportMaxKb * 1024L)
                    throw new BearHuntImportException("TooLarge");
                grid = BearHuntImport.ParseText(text, s.BearHuntImportMaxRows + 1);
            }
            else
                throw new BearHuntImportException("Empty");

            if (grid.Count == 0)
                throw new BearHuntImportException("Empty");
        }
        catch (BearHuntImportException ex)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View("Import", new AdminImportVm(hunt, null, [], null, [], ex.Code));
        }

        return View("Import", Preview(hunt, grid, BearHuntImport.Guess(grid)));
    }

    /// <summary>Re-maps the carried data with the owner's column choices.</summary>
    [HttpPost("{id:long}/import/preview")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remap(long id, [FromForm] string? data, [FromForm] ImportMappingForm map, CancellationToken ct)
    {
        if (await hunts.GetAsync(id, ct) is not { } hunt)
            return NotFound();
        var s = await settings.GetAsync(ct);
        var grid = SafeParse(data, s);
        if (grid is null)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View("Import", new AdminImportVm(hunt, null, [], null, [], "Empty"));
        }

        return View("Import", Preview(hunt, grid, map.ToMapping()));
    }

    [HttpPost("{id:long}/import/save")]
    [ValidateAntiForgeryToken]
    [RequestDeadline(DeadlineKind.Long)]
    public async Task<IActionResult> SaveImport(long id, [FromForm] string? data, [FromForm] ImportMappingForm map, CancellationToken ct)
    {
        if (await hunts.GetAsync(id, ct) is not { } hunt)
            return NotFound();
        var s = await settings.GetAsync(ct);
        var mapping = map.ToMapping();
        var grid = SafeParse(data, s);
        if (grid is null || (mapping.Name is null && mapping.GovernorId is null))
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(
                "Import",
                grid is null ? new AdminImportVm(hunt, null, [], null, [], "Empty") : Preview(hunt, grid, mapping, "NoPlayerColumn")
            );
        }

        await hunts.ApplyImportAsync(hunt, BearHuntImport.Map(grid, mapping), s, ct);
        return Back(id, "done=imported", "#results");
    }

    private static IReadOnlyList<string[]>? SafeParse(string? data, SiteSettings s)
    {
        try
        {
            var grid = BearHuntImport.ParseText(data, s.BearHuntImportMaxRows + 1);
            return grid.Count == 0 ? null : grid;
        }
        catch (BearHuntImportException)
        {
            return null;
        }
    }

    private static AdminImportVm Preview(Hunt hunt, IReadOnlyList<string[]> grid, ImportMapping mapping, string? error = null)
    {
        var width = grid.Max(r => r.Length);
        var columns = Enumerable
            .Range(0, width)
            .Select(i =>
            {
                var letter = ColumnLetter(i);
                var head = mapping.HeaderRow && i < grid[0].Length && grid[0][i].Length > 0 ? grid[0][i] : null;
                return head is null ? letter : $"{letter} · {head}";
            })
            .ToList();
        return new AdminImportVm(hunt, BearHuntImport.ToCsv(grid), columns, mapping, BearHuntImport.Map(grid, mapping), error);
    }

    internal static string ColumnLetter(int i)
    {
        var s = "";
        for (i++; i > 0; i = (i - 1) / 26)
            s = (char)('A' + (i - 1) % 26) + s;
        return s;
    }

    // ------------------------------------------------------------------ helpers --

    internal static DateTime? ParseUtc(string? value) =>
        DateTime.TryParseExact(
            value?.Trim(),
            ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var at
        )
            ? DateTime.SpecifyKind(at, DateTimeKind.Utc)
            : null;

    private static int? Small(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 100_000 ? v : null;

    private RedirectResult Back(long id, string query, string anchor = "") =>
        Redirect($"/admin/bear-hunt/{id.ToString(CultureInfo.InvariantCulture)}?{query}{anchor}");
}

/// <summary>The import's column choices as posted; an empty choice means "not imported".</summary>
public sealed class ImportMappingForm
{
    public int? Name { get; set; }
    public int? GovernorId { get; set; }
    public int? Damage { get; set; }
    public int? Rank { get; set; }
    public int? Row { get; set; }
    public int? Joined { get; set; }
    public bool HeaderRow { get; set; }

    public ImportMapping ToMapping() => new(Name, GovernorId, Damage, Rank, Row, Joined, HeaderRow);
}
