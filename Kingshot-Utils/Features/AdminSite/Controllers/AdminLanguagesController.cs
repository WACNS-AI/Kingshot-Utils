using System.Text;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Localization.Audit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminSite.Controllers;

/// <summary>
/// Owner-only Languages page: a matrix of sources against the enabled languages with the number of problems in each cell, the problems
/// of one cell, a CSV of what is missing (the hand-off to translators), the language settings and the Arabic rule set.
/// </summary>
[Route("admin/languages")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminLanguagesController(ILocalizationAudit audit) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? source, string? culture, string? problem, string? done, CancellationToken ct)
    {
        var result = await audit.RunAsync(ct);
        var src = result.Sources.FirstOrDefault(s => s.Key == source)?.Key;
        var cul = result.Cultures.FirstOrDefault(c => c == culture);
        var prob = AuditProblems.All.FirstOrDefault(p => p == problem);

        IReadOnlyList<MissingText> detail = [];
        var total = 0;
        if (src is not null && cul is not null)
        {
            var all = result.Problems.Where(p => p.SourceKey == src && p.Culture == cul && (prob is null || p.Problem == prob)).ToList();
            total = all.Count;
            detail = all.Take(AdminLanguagesPageModel.DetailLimit).ToList();
        }

        return View(new AdminLanguagesPageModel(result, src, cul, prob, detail, total, done == "rechecked" ? done : null));
    }

    [HttpGet("missing.csv")]
    public async Task<IActionResult> MissingCsv(string? culture, CancellationToken ct)
    {
        var result = await audit.RunAsync(ct);
        var cul = result.Cultures.FirstOrDefault(c => c == culture);
        var name = cul is null ? "missing-translations.csv" : $"missing-translations-{cul}.csv";
        return File(Encoding.UTF8.GetBytes(LocalizationAudit.ToCsv(result, cul)), "text/csv; charset=utf-8", name);
    }

    [HttpPost("recheck")]
    [ValidateAntiForgeryToken]
    public IActionResult Recheck()
    {
        audit.Invalidate();
        return Redirect("/admin/languages?done=rechecked");
    }
}
