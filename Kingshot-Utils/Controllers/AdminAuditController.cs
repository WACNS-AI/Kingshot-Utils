using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

public sealed record AdminAuditPageModel(
    AuditPage Page,
    AuditQuery Query,
    IReadOnlyList<string> Actions,
    int RetentionDays,
    string? Done,
    string? Error,
    string? From,
    string? To
);

/// <summary>Owner-only view of the audit log, with its retention setting.</summary>
[Route("admin/audit")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminAuditController(AuditLog audit, ISiteSettingsService settings) : Controller
{
    public const int MaxRetentionDays = 3650;

    [HttpGet("")]
    public async Task<IActionResult> Index(
        [FromQuery(Name = "action")] string? actionFilter,
        string? actor,
        string? ip,
        string? from,
        string? to,
        int page,
        string? done,
        string? error,
        CancellationToken ct
    )
    {
        var query = new AuditQuery(
            Trim(actionFilter, 80),
            Trim(actor, 100),
            Trim(ip, 45),
            Date(from),
            Date(to)?.AddDays(1),
            Math.Max(1, page)
        );
        var result = await audit.SearchAsync(query, ct);
        var s = await settings.GetAsync(ct);
        return View(
            new AdminAuditPageModel(
                result,
                query,
                await audit.ActionsAsync(ct),
                s.AuditLogRetentionDays,
                done == "saved" ? done : null,
                error == "range" ? error : null,
                Date(from) is null ? null : from,
                Date(to) is null ? null : to
            )
        );
    }

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings([FromForm] int? retentionDays, CancellationToken ct)
    {
        if (retentionDays is not (>= 0 and <= MaxRetentionDays))
            return Redirect("/admin/audit?error=range");
        var s = await settings.GetAsync(ct);
        await settings.SaveAsync(s with { AuditLogRetentionDays = retentionDays.Value }, ct);
        return Redirect("/admin/audit?done=saved");
    }

    private static string? Trim(string? s, int max)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s))
            return null;
        return s.Length <= max ? s : s[..max];
    }

    /// <summary>A yyyy-MM-dd date as UTC midnight, or null.</summary>
    internal static DateTime? Date(string? s) =>
        DateOnly.TryParseExact(s?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
        && d.Year is > 2000 and < 2200
            ? DateTime.SpecifyKind(d.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc)
            : null;
}
