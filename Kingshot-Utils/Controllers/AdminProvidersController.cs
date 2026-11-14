using Kingshot_Utils.Accounts;
using Kingshot_Utils.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

[Route("admin/providers")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminProvidersController(AuthProviderStore store) : Controller
{
    private static readonly string[] DoneCodes = ["saved", "enabled", "disabled"];

    public const int ClientIdMaxLength = 300;
    public const int SecretMaxLength = 500;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, CancellationToken ct) =>
        View(await PageAsync([], DoneCodes.FirstOrDefault(c => string.Equals(c, done, StringComparison.Ordinal)), null, null, ct));

    private async Task<AdminProvidersPageModel> PageAsync(
        IReadOnlyList<string> errors,
        string? done,
        string? errorProvider,
        string? clientId,
        CancellationToken ct
    )
    {
        var baseUrl = $"{Request.Scheme}://{Request.Host}";
        var rows = new List<AdminProviderRow>();
        foreach (var cfg in store.GetAll())
        {
            var onlyReachable = cfg.Enabled ? await store.CountUsersOnlyReachableThroughAsync(cfg.Provider, ct) : 0;
            var shownId = cfg.Provider == errorProvider && clientId is not null ? clientId : cfg.ClientId;
            rows.Add(
                new AdminProviderRow(cfg with { ClientId = shownId }, $"{baseUrl}/signin-{cfg.Provider.ToLowerInvariant()}", onlyReachable)
            );
        }

        return new AdminProvidersPageModel(rows, errors, errorProvider, done);
    }

    [HttpPost("{provider}/save")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(string provider, [FromForm] string? clientId, [FromForm] string? secret, CancellationToken ct)
    {
        if (!AuthProviders.IsKnown(provider))
            return NotFound();
        clientId = clientId?.Trim() ?? "";
        secret = string.IsNullOrWhiteSpace(secret) ? null : secret.Trim();

        var errors = new List<string>();
        if (clientId.Length is < 1 or > ClientIdMaxLength)
            errors.Add("ClientId");
        if (secret is { Length: > SecretMaxLength })
            errors.Add("SecretLength");
        // A provider with no secret yet needs one on the first save.
        if (secret is null && !store.GetAll().Any(p => p.Provider == provider && p.HasSecret))
            errors.Add("SecretRequired");

        if (errors.Count > 0)
        {
            // The secret is never echoed back; only the client ID is kept for the retry.
            return View("Index", await PageAsync(errors, null, provider, clientId, ct));
        }

        await store.SaveAsync(provider, clientId, secret, ct);
        return Redirect("/admin/providers?done=saved");
    }

    [HttpPost("{provider}/enabled")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetEnabled(string provider, [FromForm] bool enabled, CancellationToken ct)
    {
        if (!AuthProviders.IsKnown(provider))
            return NotFound();
        if (!await store.SetEnabledAsync(provider, enabled, ct))
        {
            return View("Index", await PageAsync(["NoCredentials"], null, provider, null, ct));
        }

        return Redirect(enabled ? "/admin/providers?done=enabled" : "/admin/providers?done=disabled");
    }
}

public sealed record AdminProviderRow(AuthProviderConfig Config, string RedirectUrl, int OnlyReachable);

public sealed record AdminProvidersPageModel(
    IReadOnlyList<AdminProviderRow> Providers,
    IReadOnlyList<string> Errors,
    string? ErrorProvider,
    string? Done
);
