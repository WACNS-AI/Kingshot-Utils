using Kingshot_Utils.Admin;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

[Route("admin/keys")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminKeysController(ApiKeyStore store, IApiKeyTester tester) : Controller
{
    private static readonly string[] DoneCodes = ["added", "enabled", "disabled", "deleted"];

    public const int LabelMaxLength = 80;
    public const int KeyMinLength = 8;
    public const int KeyMaxLength = 200;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, CancellationToken ct) =>
        View(new AdminKeysPageModel(await store.ListAsync(ct), [], null,
            DoneCodes.FirstOrDefault(c => string.Equals(c, done, StringComparison.Ordinal))));

    [HttpPost("add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add([FromForm] string? label, [FromForm] string? key, CancellationToken ct)
    {
        label = label?.Trim() ?? "";
        key = key?.Trim() ?? "";
        var errors = new List<string>();
        if (label.Length is < 1 or > LabelMaxLength) errors.Add("KeyLabel");
        if (key.Length is < KeyMinLength or > KeyMaxLength) errors.Add("KeyLength");

        if (errors.Count == 0)
        {
            var status = await tester.TestAsync(key, ct);
            if (status == MightPulseStatus.Ok)
            {
                await store.AddAsync(label, key, ct);
                return Redirect("/admin/keys?done=added");
            }

            errors.Add(status == MightPulseStatus.Unauthorized ? "KeyRejected" : "KeyUnreachable");
        }

        // The key is never echoed back; only the label is kept for the retry.
        return View("Index", new AdminKeysPageModel(await store.ListAsync(ct), errors, label, null));
    }

    [HttpPost("{id:int}/enabled")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetEnabled(int id, [FromForm] bool enabled, CancellationToken ct)
    {
        await store.SetEnabledAsync(id, enabled, ct);
        return Redirect(enabled ? "/admin/keys?done=enabled" : "/admin/keys?done=disabled");
    }

    [HttpPost("{id:int}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await store.DeleteAsync(id, ct);
        return Redirect("/admin/keys?done=deleted");
    }
}

public sealed record AdminKeysPageModel(IReadOnlyList<ApiKeyRecord> Keys, IReadOnlyList<string> Errors, string? Label, string? Done);
