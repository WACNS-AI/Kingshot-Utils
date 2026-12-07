using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.GiftCodes.Controllers;

/// <summary>
/// The Proxies page of the auto-redeem area: the stored proxy list, importing and checking proxies in the background, and how
/// proxies are checked. The addresses of the actions are the ones they always had (<c>/admin/gift-redeem/proxies/...</c>).
/// </summary>
[Route("admin/gift-redeem")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminRedeemProxiesController(RedeemProxyList proxyList, RedeemProxyTasks proxyTasks, ISiteSettingsService settings)
    : Controller
{
    /// <summary>The most text (pasted plus uploaded) one import may carry: tens of thousands of proxies.</summary>
    public const int MaxImportBytes = 4 * 1024 * 1024;

    private const string Page = RedeemAdminPages.Proxies;

    [HttpGet("proxies")]
    public async Task<IActionResult> Index(string? done, string? error, string? n, string? xq, string? xs, string? xt, int? xp, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return View(PageModel(s, RedeemProxySettingsForm.From(s), [], done, error, n, xq, xs, xt, xp));
    }

    private RedeemProxiesPageModel PageModel(
        SiteSettings s,
        RedeemProxySettingsForm form,
        List<string> fieldErrors,
        string? done,
        string? error,
        string? n,
        string? xq,
        string? xs,
        string? xt,
        int? xp
    )
    {
        var filter = ProxyListFilter.From(xq, xs, xt);
        var proxies = proxyList.Entries(s);
        // The proxy list can hold a thousand rows and each carries a remove form, so it is paged like every other admin list.
        var shown = filter.Apply(proxies);
        var request = PageRequest.From(xp, s.AdminListPageSize).ClampTo(shown.Count);
        var paged = Paged<GiftProxyEntry>.Of(shown.Skip(request.Offset).Take(request.Size).ToList(), shown.Count, request);
        var notices = RedeemAdminPages.Notices(done == "proxies-started" && !proxyTasks.Running ? null : done, error, n, null, null);
        if (fieldErrors.Count > 0)
            notices = notices with { Errors = [.. notices.Errors, .. fieldErrors] };
        return new RedeemProxiesPageModel(s, form, proxies, shown, paged, filter, proxyTasks.Status, notices);
    }

    /// <summary>Saves how proxies are checked and how many are kept; no other setting is touched.</summary>
    [HttpPost("proxies/settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings([FromForm] RedeemProxySettingsForm form, CancellationToken ct)
    {
        var current = await settings.GetAsync(ct);
        var errors = new List<string>();
        // A form without a field keeps the stored value.
        var checkUrl = string.IsNullOrWhiteSpace(form.ProxyCheckUrl) ? current.GiftRedeemProxyCheckUrl : form.ProxyCheckUrl.Trim();
        if (
            !Uri.TryCreate(checkUrl, UriKind.Absolute, out var checkUri)
            || checkUri.Scheme is not ("https" or "http")
            || checkUrl.Length > 300
        )
            errors.Add("CheckUrl");
        var checkSeconds = form.ProxyCheckSeconds ?? current.GiftRedeemProxyCheckSeconds;
        if (checkSeconds is not (>= 3 and <= 60))
            errors.Add("CheckSeconds");
        var checkParallel = form.ProxyCheckParallel ?? current.GiftRedeemProxyCheckParallel;
        if (checkParallel is not (>= 1 and <= RedeemProxyList.MaxParallelLimit))
            errors.Add("CheckParallel");
        var proxyMax = form.ProxyMax ?? current.GiftRedeemProxyMax;
        if (proxyMax is not (>= 1 and <= RedeemProxyList.MaxProxiesLimit))
            errors.Add("ProxyMax");
        var sourceSeconds = form.ProxySourceSeconds ?? current.GiftRedeemProxySourceSeconds;
        if (sourceSeconds is not (>= 3 and <= 120))
            errors.Add("SourceSeconds");

        if (errors.Count > 0)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View("Index", PageModel(current, form, errors, null, null, null, null, null, null, null));
        }

        await settings.SaveAsync(
            current with
            {
                GiftRedeemProxyCheckUrl = checkUrl,
                GiftRedeemProxyCheckSeconds = checkSeconds,
                GiftRedeemProxyCheckParallel = checkParallel,
                GiftRedeemProxyMax = proxyMax,
                GiftRedeemProxySourceSeconds = sourceSeconds,
            },
            ct
        );
        return Redirect(Page + "?done=saved#proxy-settings");
    }

    /// <summary>
    /// Starts checking every new proxy in the pasted text, the uploaded file (a list or a CSV table) and the lists at the
    /// given addresses, and adding the ones that work. The downloads and checks run in the background; the page shows
    /// their progress and then the report. The addresses are kept for the next import.
    /// </summary>
    [HttpPost("proxies/import")]
    [ValidateAntiForgeryToken]
    [RequestDeadline(DeadlineKind.Long)]
    [RequestSizeLimit(MaxImportBytes + 1024 * 1024)]
    [RequestFormLimits(ValueLengthLimit = MaxImportBytes, MultipartBodyLengthLimit = MaxImportBytes + 1024 * 1024)]
    public async Task<IActionResult> ImportProxies(
        [FromForm] string? proxies,
        [FromForm] string? type,
        [FromForm] string? urls,
        IFormFile? file,
        CancellationToken ct
    )
    {
        if (proxyTasks.Running)
            return Redirect(Page + "?error=proxies-busy#proxies");
        // Each source is read on its own, so a CSV header is found on the first line of the file or the pasted text.
        var texts = new List<string>(2);
        if (file is { Length: > 0 })
        {
            if (file.Length > MaxImportBytes)
                return Redirect(Page + "?error=proxies-too-big#proxies");
            using var reader = new StreamReader(file.OpenReadStream(), detectEncodingFromByteOrderMarks: true);
            var fileText = await reader.ReadToEndAsync(ct);
            if (fileText.Contains('\0', StringComparison.Ordinal))
                return Redirect(Page + "?error=proxies-file#proxies");
            if (!string.IsNullOrWhiteSpace(fileText))
                texts.Add(fileText.Replace("\r", "", StringComparison.Ordinal));
        }

        if (!string.IsNullOrWhiteSpace(proxies))
            texts.Add(proxies.Replace("\r", "", StringComparison.Ordinal));

        if (!RedeemProxySources.TryParseUrls(urls, out var sourceUrls))
            return Redirect(Page + "?error=proxies-url#proxies");
        if (texts.Count == 0 && sourceUrls.Count == 0)
            return Redirect(Page + "?error=proxies-missing#proxies");
        var length = texts.Sum(t => t.Length);
        if (length > MaxImportBytes)
            return Redirect(Page + "?error=proxies-too-big#proxies");

        // The addresses are kept, so the next import can download the same lists again.
        var current = await settings.GetAsync(ct);
        if (!current.GiftRedeemProxySources.SequenceEqual(sourceUrls, StringComparer.Ordinal))
            await settings.SaveAsync(current with { GiftRedeemProxySources = sourceUrls }, ct);
        var scheme = RedeemProxy.Schemes.Contains(type ?? "") ? type! : "http";
        return proxyTasks.TryStartImport(texts, scheme, sourceUrls, MaxImportBytes - length)
            ? Redirect(Page + "?done=proxies-started#proxies")
            : Redirect(Page + "?error=proxies-busy#proxies");
    }

    /// <summary>Starts checking every stored proxy in the background.</summary>
    [HttpPost("proxies/check")]
    [ValidateAntiForgeryToken]
    public IActionResult CheckProxies() =>
        proxyTasks.TryStartCheck()
            ? Redirect(Page + "?done=proxies-started#proxies")
            : Redirect(Page + "?error=proxies-busy#proxies");

    /// <summary>Starts checking every proxy again and removing the ones that do not work, in the background.</summary>
    [HttpPost("proxies/prune")]
    [ValidateAntiForgeryToken]
    public IActionResult PruneProxies() =>
        proxyTasks.TryStartPrune()
            ? Redirect(Page + "?done=proxies-started#proxies")
            : Redirect(Page + "?error=proxies-busy#proxies");

    /// <summary>Stops the proxy run going now; an import keeps the working proxies it found.</summary>
    [HttpPost("proxies/stop")]
    [ValidateAntiForgeryToken]
    public IActionResult StopProxies()
    {
        proxyTasks.Stop();
        return Redirect(Page + "#proxies");
    }

    /// <summary>Hides the last proxy run's report.</summary>
    [HttpPost("proxies/dismiss")]
    [ValidateAntiForgeryToken]
    public IActionResult DismissProxies()
    {
        proxyTasks.Dismiss();
        return Redirect(Page + "#proxies");
    }

    /// <summary>The proxy run's progress, polled by the page while it runs.</summary>
    [HttpGet("proxies/status")]
    public IActionResult ProxyStatus()
    {
        var t = proxyTasks.Status;
        return Json(
            new
            {
                state = t is null ? "idle"
                : t.Running ? "running"
                : "done",
                kind = t?.Kind,
                processed = t?.Done ?? 0,
                total = t?.Total ?? 0,
            }
        );
    }

    [HttpPost("proxies/{id}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveProxy(string id, CancellationToken ct)
    {
        if (proxyTasks.Running)
            return Redirect(Page + "?error=proxies-busy#proxies");
        return id is { Length: 12 } && id.All(char.IsAsciiHexDigitLower) && await proxyList.RemoveAsync(id, ct)
            ? Redirect(Page + "?done=proxy-removed#proxies")
            : Redirect(Page + "?error=missing#proxies");
    }

    [HttpPost("proxies/clear")]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    public async Task<IActionResult> ClearProxies(CancellationToken ct)
    {
        if (proxyTasks.Running)
            return Redirect(Page + "?error=proxies-busy#proxies");
        var removed = await proxyList.RemoveAllAsync(ct);
        return Redirect(string.Create(CultureInfo.InvariantCulture, $"{Page}?done=proxies-cleared&n={removed}#proxies"));
    }

}
