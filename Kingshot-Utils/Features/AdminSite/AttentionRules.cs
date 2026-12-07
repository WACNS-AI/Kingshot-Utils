using System.Globalization;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;

namespace Kingshot_Utils.Features.AdminSite;

public enum AttentionLevel
{
    Bad,
    Warn,
    Ok,
    Off,
    Unknown,
}

/// <summary>One tile of the Overview. Id is one of: claims, codes, keys, accounts, redeem, proxies, errors, crawler, database.</summary>
public sealed record AttentionItem(
    string Id,
    AttentionLevel Level,
    string SummaryKey,
    IReadOnlyList<string> SummaryArgs,
    string Href,
    long? Count = null
)
{
    public bool NeedsAttention => Level is AttentionLevel.Bad or AttentionLevel.Warn;
}

/// <summary>Every threshold of the Overview. Pure: the service gathers the inputs, this decides the levels.</summary>
public static class AttentionRules
{
    private static string Num(long n) => n.ToString(CultureInfo.InvariantCulture);

    public static bool IsUsable(ApiKeyHealth h, DateTimeOffset now) =>
        h.Enabled && !h.Invalid && !h.BreakerOpen && !(h.BlockedUntil is { } b && b > now) && h.Latest?.RemainingDailyAt(now) is not <= 0;

    public static AttentionItem Claims(long open) =>
        open == 0
            ? new AttentionItem("claims", AttentionLevel.Ok, "Admin.Overview.Claims.None", [], "/admin/claims")
            : new AttentionItem("claims", AttentionLevel.Warn, "Admin.Overview.Claims.Waiting", [Num(open)], "/admin/claims", open);

    public static AttentionItem Codes(long pending) =>
        pending == 0
            ? new AttentionItem("codes", AttentionLevel.Ok, "Admin.Overview.Codes.None", [], "/admin/gift-codes")
            : new AttentionItem("codes", AttentionLevel.Warn, "Admin.Overview.Codes.Waiting", [Num(pending)], "/admin/gift-codes", pending);

    public static AttentionItem Keys(IReadOnlyList<ApiKeyHealth> keys, DateTimeOffset now)
    {
        const string href = "/admin/keys";
        if (keys.Count == 0)
            return new AttentionItem("keys", AttentionLevel.Warn, "Admin.Overview.Keys.None", [], href);

        var usable = keys.Count(k => IsUsable(k, now));
        if (usable == 0)
            return new AttentionItem("keys", AttentionLevel.Bad, "Admin.Overview.Keys.NoneUsable", [Num(keys.Count)], href);
        if (usable < keys.Count)
            return new AttentionItem("keys", AttentionLevel.Warn, "Admin.Overview.Keys.Some", [Num(usable), Num(keys.Count)], href);
        return new AttentionItem("keys", AttentionLevel.Ok, "Admin.Overview.Keys.All", [Num(keys.Count)], href);
    }

    public static AttentionItem Accounts(IReadOnlyList<ApiKeyHealth> keys, DateTimeOffset now)
    {
        const string href = "/admin/api-accounts";
        if (keys.Count == 0)
            return new AttentionItem("accounts", AttentionLevel.Off, "Admin.Overview.Accounts.None", [], href);

        var groups = keys.GroupBy(k => k.AccountGroup, StringComparer.OrdinalIgnoreCase).ToList();
        var broken = groups.Count(g => !g.Any(k => IsUsable(k, now)));
        if (broken == groups.Count)
            return new AttentionItem("accounts", AttentionLevel.Bad, "Admin.Overview.Accounts.AllDown", [Num(groups.Count)], href);
        if (broken > 0)
            return new AttentionItem(
                "accounts",
                AttentionLevel.Warn,
                "Admin.Overview.Accounts.SomeDown",
                [Num(broken), Num(groups.Count)],
                href
            );
        return new AttentionItem("accounts", AttentionLevel.Ok, "Admin.Overview.Accounts.AllUp", [Num(groups.Count)], href);
    }

    public static AttentionItem Redeem(bool enabled, RedeemState state, DateTime nowUtc)
    {
        const string href = "/admin/gift-redeem";
        if (!enabled)
            return new AttentionItem("redeem", AttentionLevel.Off, "Admin.Overview.Redeem.Off", [], href);
        if (state.IsPaused(nowUtc))
        {
            // The reason code goes through as-is; the view translates it through Admin.Overview.Pause.<reason>.
            var level = state.PauseReason == GiftRedeemService.PauseOwner ? AttentionLevel.Warn : AttentionLevel.Bad;
            return new AttentionItem("redeem", level, "Admin.Overview.Redeem.Paused", [state.PauseReason!], href);
        }
        return new AttentionItem("redeem", AttentionLevel.Ok, "Admin.Overview.Redeem.Running", [], href);
    }

    public static AttentionItem Proxies(bool redeemEnabled, IReadOnlyList<ExitStatus> exits, DateTime nowUtc)
    {
        const string href = "/admin/gift-redeem/exits";
        if (!redeemEnabled)
            return new AttentionItem("proxies", AttentionLevel.Off, "Admin.Overview.Proxies.Off", [], href);
        if (!exits.Any(e => e.IsProxy))
            return new AttentionItem("proxies", AttentionLevel.Off, "Admin.Overview.Proxies.DirectOnly", [], href);

        var total = exits.Count;
        var ready = exits.Count(e => e.CoolingUntilUtc is null || e.CoolingUntilUtc <= nowUtc);
        if (ready == 0)
            return new AttentionItem("proxies", AttentionLevel.Bad, "Admin.Overview.Proxies.AllCooling", [], href);
        if (ready < total)
            return new AttentionItem("proxies", AttentionLevel.Warn, "Admin.Overview.Proxies.Some", [Num(ready), Num(total)], href);
        return new AttentionItem("proxies", AttentionLevel.Ok, "Admin.Overview.Proxies.Ready", [Num(ready), Num(total)], href);
    }

    public static AttentionItem Errors(long count, bool capped, int hours)
    {
        const string href = "/admin/errors";
        if (count == 0)
            return new AttentionItem("errors", AttentionLevel.Ok, "Admin.Overview.Errors.None", [Num(hours)], href);

        var countText = count.ToString("N0", CultureInfo.InvariantCulture) + (capped ? "+" : "");
        return new AttentionItem("errors", AttentionLevel.Warn, "Admin.Overview.Errors.Some", [countText, Num(hours)], href, count);
    }

    public static AttentionItem Crawler(bool enabled, DateTimeOffset? lastTickUtc, string? lastError)
    {
        const string href = "/admin/crawler";
        if (!enabled)
            return new AttentionItem("crawler", AttentionLevel.Off, "Admin.Overview.Crawler.Off", [], href);
        // The error text can hold a URL, so it is never passed on; the crawler page shows it.
        if (!string.IsNullOrWhiteSpace(lastError))
            return new AttentionItem("crawler", AttentionLevel.Warn, "Admin.Overview.Crawler.Error", [], href);
        if (lastTickUtc is null)
            return new AttentionItem("crawler", AttentionLevel.Ok, "Admin.Overview.Crawler.Waiting", [], href);
        return new AttentionItem("crawler", AttentionLevel.Ok, "Admin.Overview.Crawler.Running", [], href);
    }

    /// <summary>
    /// A background job that failed or went quiet. The id is <c>job-&lt;name&gt;</c>. The error text is never passed on (it can
    /// hold a URL); the panel and the job's page show it. Null when the job needs no attention.
    /// </summary>
    public static AttentionItem? Job(JobRowView row) =>
        row.State switch
        {
            JobDisplay.Failed => new AttentionItem("job-" + row.Job, AttentionLevel.Bad, "Admin.Overview.Job.Failed", [], row.Href),
            JobDisplay.Stalled => new AttentionItem("job-" + row.Job, AttentionLevel.Bad, "Admin.Overview.Job.Stalled", [], row.Href),
            _ => null,
        };

    public static AttentionItem Database(bool reachable) =>
        reachable
            ? new AttentionItem("database", AttentionLevel.Ok, "Admin.Overview.Database.Ok", [], "/admin/status")
            : new AttentionItem("database", AttentionLevel.Bad, "Admin.Overview.Database.Down", [], "/admin/status");

    public static AttentionItem Unknown(string id, string href) => new(id, AttentionLevel.Unknown, "Admin.Overview.Unknown", [], href);
}

/// <summary>The tiles, plus the Background jobs panel and the Needs you queue (null where a caller has none to show, or the queue is off).</summary>
public sealed record AdminOverview(IReadOnlyList<AttentionItem> Items, JobsPanel? Jobs = null, NeedsYouResult? Queue = null)
{
    public IReadOnlyList<AttentionItem> Attention => Items.Where(i => i.NeedsAttention).OrderBy(i => i.Level).ToList();

    public IReadOnlyList<AttentionItem> Clear => Items.Where(i => !i.NeedsAttention).ToList();
}
