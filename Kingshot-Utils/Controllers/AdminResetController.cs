using Kingshot_Utils.Admin;
using Kingshot_Utils.Data.Reset;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Search;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>One data group on the page: its tables and how big they are (an estimate).</summary>
public sealed record ResetGroupRow(DataGroup Group, IReadOnlyList<string> Tables, long Rows, long Bytes);

public sealed record AdminResetPageModel(
    IReadOnlyList<ResetGroupRow> Groups,
    IReadOnlyList<string> Kept,
    DataResetStatus Status,
    bool RebuildRunning,
    string? Done
);

/// <summary>Owner-only "start from zero": clear chosen data groups in the background, or reset the whole site.</summary>
[Route("admin/data/reset")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminResetController(DataReset reset, IFactoryReset factory, SearchRebuildJob rebuild, IConfiguration config)
    : Controller
{
    /// <summary>Typed to clear groups (the same word as deleting the stored data).</summary>
    public const string ConfirmWord = AdminDataController.DeleteAllWord;

    /// <summary>Typed to reset the whole site.</summary>
    public const string FactoryWord = "FACTORY RESET";

    private static readonly string[] DoneCodes = ["started", "already", "factory", "nopassword"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, CancellationToken ct)
    {
        var sizes = await reset.SizesAsync(ct);
        var groups = DataGroups
            .Tables.Select(g => new ResetGroupRow(g.Key, g.Value, sizes[g.Key].Rows, sizes[g.Key].Bytes))
            .OrderBy(g => g.Group)
            .ToList();
        return View(
            new AdminResetPageModel(
                groups,
                DataGroups.Kept,
                await reset.StatusAsync(ct),
                (await rebuild.StatusAsync(ct)).State == SearchRebuildState.Running,
                DoneCodes.FirstOrDefault(c => c == done)
            )
        );
    }

    /// <summary>The wipe's progress, polled by the page while one runs.</summary>
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var s = await reset.StatusAsync(ct);
        return Json(
            new
            {
                state = s.State.ToLowerInvariant(),
                groups = s.Groups,
                tablesDone = s.TablesDone,
                tablesTotal = s.TablesTotal,
                currentTable = s.CurrentTable,
                startedUtc = s.StartedUtc,
                finishedUtc = s.FinishedUtc,
                error = s.Error,
            }
        );
    }

    [HttpPost("")]
    [ValidateAntiForgeryToken]
    [RequestDeadline(DeadlineKind.Long)]
    public async Task<IActionResult> Start(
        [FromForm] string[]? groups,
        [FromForm] string? all,
        [FromForm] string? confirm,
        CancellationToken ct
    )
    {
        if (!string.Equals(confirm?.Trim(), ConfirmWord, StringComparison.Ordinal))
            return BadRequest();

        var chosen = new List<DataGroup>();
        foreach (var name in groups ?? [])
        {
            if (!Enum.TryParse<DataGroup>(name, out var group) || !Enum.IsDefined(group) || name != group.ToString())
                return BadRequest();
            chosen.Add(group);
        }

        if (string.Equals(all, "on", StringComparison.Ordinal))
            chosen.AddRange(Enum.GetValues<DataGroup>());
        if (chosen.Count == 0)
            return BadRequest();

        var started = await reset.TryStartAsync(chosen, Actor(), ct);
        return Redirect("/admin/data/reset?done=" + (started ? "started" : "already"));
    }

    [HttpPost("factory")]
    [ValidateAntiForgeryToken]
    [RequestDeadline(DeadlineKind.None)] // never interrupted half-way and ignores cancellation on purpose, so a deadline means nothing
    public async Task<IActionResult> Factory([FromForm] string? confirm, CancellationToken ct)
    {
        if (!string.Equals(confirm?.Trim(), FactoryWord, StringComparison.Ordinal))
            return BadRequest();
        if (await reset.IsRunningAsync(ct) || (await rebuild.StatusAsync(ct)).State == SearchRebuildState.Running)
            return Redirect("/admin/data/reset?done=already");
        // The reset drops admin_credentials, so afterwards the initial password is the only way back in as the owner.
        if (config["Admin:InitialPassword"] is not { Length: > 0 })
            return Redirect("/admin/data/reset?done=nopassword");

        // Not tied to the request: a dropped connection must not leave the schema half dropped.
        await factory.RunAsync(Actor(), CancellationToken.None);
        return Redirect("/admin/data/reset?done=factory");
    }

    private string Actor() => User.Identity?.Name is { Length: > 0 } name ? name : "owner";
}
