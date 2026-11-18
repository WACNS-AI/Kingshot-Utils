using Kingshot_Utils.Admin;
using Kingshot_Utils.MightPulse.Keys;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

[Route("admin/api-accounts")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminApiAccountsController(ApiKeyAccountStore accounts, ApiKeyPool pool) : Controller
{
    public const int NameMaxLength = 80;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, CancellationToken ct) =>
        View(await PageAsync([], done is "added" or "renamed" or "deleted" ? done : null, null, ct));

    [HttpPost("add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add([FromForm] string? name, CancellationToken ct)
    {
        name = name?.Trim() ?? "";
        if (name.Length is < 1 or > NameMaxLength)
            return View("Index", await PageAsync(["Name"], null, name, ct));
        try
        {
            await accounts.CreateAsync(name, ct);
            return Redirect("/admin/api-accounts?done=added");
        }
        catch (DuplicateApiKeyAccountException)
        {
            return View("Index", await PageAsync(["Duplicate"], null, name, ct));
        }
    }

    [HttpPost("{id:int}/rename")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Rename(int id, [FromForm] string? name, CancellationToken ct)
    {
        name = name?.Trim() ?? "";
        if (name.Length is < 1 or > NameMaxLength)
            return View("Index", await PageAsync(["Name"], null, null, ct));
        try
        {
            if (!await accounts.RenameAsync(id, name, ct))
                return NotFound();
            await pool.ReloadAsync(ct);
            return Redirect("/admin/api-accounts?done=renamed");
        }
        catch (DuplicateApiKeyAccountException)
        {
            return View("Index", await PageAsync(["Duplicate"], null, null, ct));
        }
    }

    [HttpPost("{id:int}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct) =>
        await accounts.DeleteEmptyAsync(id, ct) > 0
            ? Redirect("/admin/api-accounts?done=deleted")
            : View("Index", await PageAsync(["InUse"], null, null, ct));

    private async Task<AdminApiAccountsPageModel> PageAsync(IReadOnlyList<string> errors, string? done, string? name, CancellationToken ct) =>
        new(await accounts.ListAsync(ct), errors, done, name);
}

public sealed record AdminApiAccountsPageModel(
    IReadOnlyList<ApiKeyAccount> Accounts,
    IReadOnlyList<string> Errors,
    string? Done,
    string? Name
);
