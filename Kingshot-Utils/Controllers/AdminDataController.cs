using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>Owner page over the stored MightPulse copies: counts, search, and refresh / delete (also from memory).</summary>
[Route("admin/data")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminDataController(
    StoredResourceStore store,
    RefreshService refresh,
    MightPulseCache cache,
    ISiteSettingsService settings,
    IMySqlDb db,
    Kingshot_Utils.Images.ImageStore images
) : Controller
{
    public const int ResultLimit = 100;
    public const string DeleteAllWord = "DELETE";

    private static readonly string[] DoneCodes =
    [
        "refreshed",
        "pending",
        "notfound",
        "failed",
        "deleted",
        "deleted-all",
        "home",
        "nohome",
        "images-saved",
        "images-cleared",
    ];
    private static readonly string[] OutcomeCodes = ["ok", "pending", "notfound", "failed", "nokey", "blocked"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, string? done, string? error, string? r, CancellationToken ct)
    {
        q = q?.Trim();
        if (q is { Length: > 200 })
            q = q[..200];
        var s = await settings.GetAsync(ct);
        var home = new List<(string Key, string Outcome)>();
        if (string.Equals(done, "home", StringComparison.Ordinal) && s.HomeKingdomId is { } kid && r is not null)
        {
            var keys = HomeRefreshJob.HomeResources(kid, s.HomeAllianceTag).Select(x => x.Key).ToList();
            var outcomes = r.Split(',').Select(o => OutcomeCodes.Contains(o, StringComparer.Ordinal) ? o : "failed").ToList();
            for (var i = 0; i < Math.Min(keys.Count, outcomes.Count); i++)
                home.Add((keys[i], outcomes[i]));
        }

        var copies = await store.SearchAsync(q, ResultLimit, ct);
        var userIds = copies.Where(c => c.RefreshedByUserId is not null).Select(c => c.RefreshedByUserId!.Value).Distinct().ToList();
        var users = new Dictionary<long, string>();
        if (userIds.Count > 0)
        {
            foreach (
                var u in await db.QueryAsync<UserName>(
                    "SELECT id AS Id, display_name AS DisplayName FROM users WHERE id IN @userIds",
                    new { userIds },
                    ct: ct
                )
            )
                users[u.Id] = u.DisplayName;
        }

        return View(
            new AdminDataPageModel(
                await store.StatsAsync(ct),
                await store.KindCountsAsync(ct),
                copies,
                q,
                DoneCodes.FirstOrDefault(c => string.Equals(c, done, StringComparison.Ordinal)),
                error is "confirm" or "images" ? error : null,
                home,
                s.HomeKingdomId is not null,
                users,
                await images.StatsAsync(ct),
                string.Join("\n", s.ImageSourceHosts),
                s.ImageMaxKilobytes,
                s.ImageRefreshDays
            )
        );
    }

    private sealed class UserName
    {
        public long Id { get; set; }
        public string DisplayName { get; set; } = "";
    }

    [HttpPost("refresh")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Refresh([FromForm] string? resourceKey, CancellationToken ct)
    {
        if (!MightPulseResource.TryParse(resourceKey, out var resource) || resource is null)
            return BadRequest();
        var result = await refresh.RefreshWithOutcomeAsync(resource, ct, adminOverride: true);
        var code = result.Outcome switch
        {
            RefreshService.Ok => "refreshed",
            RefreshService.ApiPending => "pending",
            RefreshService.NotFound => "notfound",
            _ => "failed",
        };
        return Redirect("/admin/data?done=" + code);
    }

    [HttpPost("delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete([FromForm] string? resourceKey, CancellationToken ct)
    {
        if (!MightPulseResource.TryParse(resourceKey, out var resource) || resource is null)
            return BadRequest();
        await store.DeleteAsync(resource.Key, ct);
        // The memory copy (and a remembered NotFound) would otherwise keep being served.
        cache.Remove(resource.Key);
        cache.Remove(ResilientMightPulseClient.NegativeKey(resource.Key));
        return Redirect("/admin/data?done=deleted");
    }

    [HttpPost("delete-all")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAll([FromForm] string? confirm, CancellationToken ct)
    {
        if (!string.Equals(confirm?.Trim(), DeleteAllWord, StringComparison.Ordinal))
            return Redirect("/admin/data?error=confirm");
        await store.DeleteAllAsync(ct);
        cache.Clear();
        return Redirect("/admin/data?done=deleted-all");
    }

    [HttpPost("images")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveImages(
        [FromForm] string? hosts,
        [FromForm] int? maxKilobytes,
        [FromForm] int? refreshDays,
        CancellationToken ct
    )
    {
        var list = (hosts ?? "")
            .Split(['\n', '\r', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(h => h.ToLowerInvariant())
            .Distinct()
            .ToList();
        var hostsOk = list.Count <= 50 && list.All(h => h.Length <= 253 && Uri.CheckHostName(h) == UriHostNameType.Dns);
        if (!hostsOk || maxKilobytes is not (>= 1 and <= 16384) || refreshDays is not (>= 0 and <= 3650))
            return Redirect("/admin/data?error=images");
        var s = await settings.GetAsync(ct);
        await settings.SaveAsync(
            s with
            {
                ImageSourceHosts = list,
                ImageMaxKilobytes = maxKilobytes.Value,
                ImageRefreshDays = refreshDays.Value,
            },
            ct
        );
        return Redirect("/admin/data?done=images-saved");
    }

    [HttpPost("images-clear")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClearImages(CancellationToken ct)
    {
        await images.ClearAsync(ct);
        return Redirect("/admin/data?done=images-cleared");
    }

    [HttpPost("refresh-home")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RefreshHome(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        if (s.HomeKingdomId is not { } kid)
            return Redirect("/admin/data?done=nohome");

        var outcomes = new List<string>();
        foreach (var resource in HomeRefreshJob.HomeResources(kid, s.HomeAllianceTag))
        {
            var result = await refresh.RefreshWithOutcomeAsync(resource, ct, adminOverride: true);
            outcomes.Add(OutcomeCodes.Contains(result.Outcome, StringComparer.Ordinal) ? result.Outcome : "failed");
        }

        return Redirect("/admin/data?done=home&r=" + string.Join(',', outcomes));
    }
}

public sealed record AdminDataPageModel(
    StoredStats Stats,
    IReadOnlyList<KindCount> Kinds,
    IReadOnlyList<StoredCopy> Copies,
    string? Query,
    string? Done,
    string? Error,
    IReadOnlyList<(string Key, string Outcome)> HomeResults,
    bool HasHome,
    IReadOnlyDictionary<long, string> Users,
    Kingshot_Utils.Images.ImageStats Images,
    string ImageHosts,
    int ImageMaxKilobytes,
    int ImageRefreshDays
);
