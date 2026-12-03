using Kingshot_Utils.Admin;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

[Route("admin/keys")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminKeysController(ApiKeyStore store, ApiKeyAccountStore accounts, IApiKeyTester tester, ApiKeyPool pool, ApiKeyUsageService usage) : Controller
{
    private static readonly string[] DoneCodes = ["added", "enabled", "disabled", "deleted", "checked", "check-failed", "group-saved"];

    public const int LabelMaxLength = 80;
    public const int KeyMinLength = 8;
    public const int KeyMaxLength = 200;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, CancellationToken ct) =>
        View(await PageAsync([], null, DoneCodes.FirstOrDefault(c => string.Equals(c, done, StringComparison.Ordinal)), ct));

    private async Task<AdminKeysPageModel> PageAsync(IReadOnlyList<string> errors, string? label, string? done, CancellationToken ct, int? selectedAccountId = null)
    {
        var keys = await store.ListAsync(ct);
        var accountList = await accounts.ListAsync(ct);
        ApiKeyUsageSummary summary = new([], 0, 0, 0, 0, 0);
        using (var budget = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            budget.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                foreach (var key in keys.Where(k => k.TierCheckedUtc is null && !k.Undecryptable))
                    await CheckAsync(key.Id, budget.Token);
                summary = await usage.GetAsync(budget.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && budget.IsCancellationRequested)
            {
                // Management controls remain available while the provider is unavailable.
            }
        }

        keys = await store.ListAsync(ct);
        await pool.EnsureLoadedAsync(ct);
        return new AdminKeysPageModel(keys, pool.Snapshot(), summary, errors, label, done,
            accountList, selectedAccountId ?? accountList.FirstOrDefault(a => a.GroupKey == "default")?.Id);
    }

    [HttpPost("add")]
    [ValidateAntiForgeryToken]
    [Diagnostics.RequestDeadline(Diagnostics.DeadlineKind.Long)] // calls /usage, like test-connection
    public async Task<IActionResult> Add([FromForm] string? label, [FromForm] string? key, [FromForm] int? accountId, CancellationToken ct)
    {
        label = label?.Trim() ?? "";
        key = key?.Trim() ?? "";
        var accountGroup = accountId is { } selected ? await accounts.GroupKeyAsync(selected, ct) : null;
        var errors = new List<string>();
        if (label.Length > LabelMaxLength)
            errors.Add("KeyLabel");
        if (key.Length is < KeyMinLength or > KeyMaxLength)
            errors.Add("KeyLength");
        if (accountGroup is null)
            errors.Add("AccountRequired");

        if (errors.Count == 0)
        {
            var check = await tester.TestAsync(key, ct);
            if (check.Status == MightPulseStatus.Ok)
            {
                try
                {
                    var id = await store.AddAsync(label, key, ct, accountGroup!);
                    await store.SetTierAsync(id, check.Mighty, ct);
                    return Redirect("/admin/keys?done=added");
                }
                catch (DuplicateApiKeyException)
                {
                    errors.Add("KeyDuplicate");
                }
            }
            else
                errors.Add(check.Status == MightPulseStatus.Unauthorized ? "KeyRejected" : "KeyUnreachable");
        }

        // The key is never echoed back; keep only the label and selected account for the retry.
        return View("Index", await PageAsync(errors, label, null, ct, accountId));
    }

    [HttpPost("{id:int}/account")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetAccount(int id, [FromForm] int? accountId, CancellationToken ct)
    {
        var accountGroup = accountId is { } selected ? await accounts.GroupKeyAsync(selected, ct) : null;
        if (accountGroup is null)
            return View("Index", await PageAsync(["AccountRequired"], null, null, ct));
        await store.SetAccountGroupAsync(id, accountGroup, ct);
        return Redirect("/admin/keys?done=group-saved");
    }

    [HttpPost("{id:int}/enabled")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetEnabled(int id, [FromForm] bool enabled, CancellationToken ct)
    {
        await store.SetEnabledAsync(id, enabled, ct);
        return Redirect(enabled ? "/admin/keys?done=enabled" : "/admin/keys?done=disabled");
    }

    [HttpPost("{id:int}/check")]
    [ValidateAntiForgeryToken]
    [Diagnostics.RequestDeadline(Diagnostics.DeadlineKind.Long)] // calls /usage, like test-connection
    public async Task<IActionResult> Check(int id, CancellationToken ct) =>
        Redirect(await CheckAsync(id, ct) ? "/admin/keys?done=checked" : "/admin/keys?done=check-failed");

    /// <summary>Asks /usage whether the key is on the Mighty plan and stores the answer. False when it could not tell.</summary>
    private async Task<bool> CheckAsync(int id, CancellationToken ct)
    {
        if (await store.SecretOfAsync(id, ct) is not { } secret)
            return false;
        var check = await tester.TestAsync(secret, ct);
        if (check.Status != MightPulseStatus.Ok || check.Mighty is null)
            return false;
        await store.SetTierAsync(id, check.Mighty, ct);
        return true;
    }

    [HttpPost("{id:int}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        await store.DeleteAsync(id, ct);
        return Redirect("/admin/keys?done=deleted");
    }
}

public sealed record AdminKeysPageModel(
    IReadOnlyList<ApiKeyRecord> Keys,
    IReadOnlyList<ApiKeyHealth> Health,
    ApiKeyUsageSummary Usage,
    IReadOnlyList<string> Errors,
    string? Label,
    string? Done,
    IReadOnlyList<ApiKeyAccount> Accounts,
    int? SelectedAccountId
);
