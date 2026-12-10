using System.Globalization;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>Shared by the sources that count waiting rows: a capped count and the oldest creation time, from one indexed read.</summary>
internal static class QueueCounts
{
    public const int Cap = AdminOverviewStore.CountCap;

    private sealed class Row
    {
        public long Count { get; set; }
        public DateTime? Oldest { get; set; }
    }

    /// <summary><paramref name="innerSql"/> selects one column (the creation time), oldest first, and ends before the LIMIT.</summary>
    public static async Task<(int Count, DateTime? OldestUtc)> OldestAsync(IMySqlDb db, string innerSql, CancellationToken ct)
    {
        var rows = await db.QueryAsync<Row>(
            $"SELECT COUNT(*) AS Count, MIN(t.created) AS Oldest FROM ({innerSql} LIMIT {Cap + 1}) t",
            ct: ct
        );
        var row = rows.FirstOrDefault();
        var count = (int)Math.Min(row?.Count ?? 0, Cap);
        return (count, row?.Oldest is { } o ? DateTime.SpecifyKind(o, DateTimeKind.Utc) : null);
    }

    public static string N(long n) => n.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Ownership claims waiting for the owner (<c>governor_claims</c>, <c>ix_governor_claims_status</c>).</summary>
public sealed class ClaimsQueueSource(IMySqlDb db, ISettings settings) : INeedsYouSource
{
    public string Group => "claims";

    public async Task<IReadOnlyList<NeedsYouItem>> ListAsync(DateTime nowUtc, CancellationToken ct)
    {
        var (count, oldest) = await QueueCounts.OldestAsync(
            db,
            "SELECT created_utc AS created FROM governor_claims WHERE status = 'open' ORDER BY created_utc",
            ct
        );
        if (count == 0)
            return [];
        var severity = QueueRules.Claims(oldest, nowUtc, await settings.GetAsync(AdminQueueSettings.ClaimBadHours, ct));
        return [new("claims.open", Group, severity, "Queue.Claims.Open", [QueueCounts.N(count)], count, oldest, "/admin/claims", "Queue.Action.Review")];
    }
}

/// <summary>Privacy requests waiting for a decision (<c>player_removal_requests</c>, <c>ix_removal_requests_status</c>). Counts only, no player data.</summary>
public sealed class PrivacyQueueSource(IMySqlDb db, ISettings settings) : INeedsYouSource
{
    public string Group => "privacy";

    public async Task<IReadOnlyList<NeedsYouItem>> ListAsync(DateTime nowUtc, CancellationToken ct)
    {
        var (count, oldest) = await QueueCounts.OldestAsync(
            db,
            "SELECT created_utc AS created FROM player_removal_requests WHERE status = 'pending' ORDER BY created_utc",
            ct
        );
        if (count == 0)
            return [];
        var target = await settings.GetAsync(Kingshot_Utils.Features.Privacy.PrivacySettings.RemovalReviewTargetDays, ct);
        var severity = QueueRules.Removals(oldest, nowUtc, target);
        return [new("removals.pending", Group, severity, "Queue.Removals.Pending", [QueueCounts.N(count), QueueCounts.N(target)], count, oldest, "/admin/removals", "Queue.Action.Open")];
    }
}

/// <summary>Gift codes found by an untrusted source that wait for approval (<c>gift_codes</c>, <c>ix_gift_codes_status</c>).</summary>
public sealed class CodesQueueSource(IMySqlDb db) : INeedsYouSource
{
    public string Group => "codes";

    public async Task<IReadOnlyList<NeedsYouItem>> ListAsync(DateTime nowUtc, CancellationToken ct)
    {
        var (count, oldest) = await QueueCounts.OldestAsync(
            db,
            "SELECT first_seen_utc AS created FROM gift_codes WHERE status = 'pending' ORDER BY first_seen_utc",
            ct
        );
        return count == 0
            ? []
            : [new("codes.pending", Group, QueueSeverity.Warn, "Queue.Codes.Pending", [QueueCounts.N(count)], count, oldest, "/admin/gift-codes", "Queue.Action.Approve")];
    }
}

/// <summary>
/// Data sources that are failing: gift code source pages, and the MightPulse API and the website reader (one share of failed calls each, from
/// <c>api_calls</c> through <c>ix_api_calls_utc</c>). Reports only; it never pauses a source.
/// </summary>
public sealed class SourcesQueueSource(GiftCodeSourceStore giftSources, IMySqlDb db, ISettings settings) : INeedsYouSource
{
    // A call counts as failed when the data service or the website could not answer. Not found and quota are not failures of the source.
    private static readonly string[] FailedStatuses = ["Unavailable", "LookupFailed", "Forbidden", "Unauthorized"];

    public string Group => "sources";

    private sealed class CallRow
    {
        public int Site { get; set; }
        public long Total { get; set; }
        public decimal Failed { get; set; }
    }

    public async Task<IReadOnlyList<NeedsYouItem>> ListAsync(DateTime nowUtc, CancellationToken ct)
    {
        var items = new List<NeedsYouItem>();
        var stale = await settings.GetAsync(AdminQueueSettings.SourceStaleHours, ct);
        var all = (await giftSources.AllAsync(ct)).Where(s => s.Enabled).ToList();
        var failing = all.Where(s => (s.State is SourceState.Failed or SourceState.Unavailable) && QueueRules.SourceIsStale(s.LastOkUtc, nowUtc, stale)).ToList();
        // Bad when every enabled source is failing, so no gift code can arrive; otherwise Warn.
        var severity = failing.Count == all.Count ? QueueSeverity.Bad : QueueSeverity.Warn;
        foreach (var s in failing)
        {
            if (s.LastOkUtc is { } ok)
            {
                var hours = (int)Math.Max(0, (nowUtc - ok).TotalHours);
                items.Add(new($"sources.gift.{s.Id}", Group, severity, "Queue.Sources.Gift.Failing", [s.Name, QueueCounts.N(hours)], 1, ok, "/admin/gift-codes", "Queue.Action.Open"));
            }
            else
                items.Add(new($"sources.gift.{s.Id}", Group, severity, "Queue.Sources.Gift.NeverRead", [s.Name], 1, null, "/admin/gift-codes", "Queue.Action.Open"));
        }

        var window = await settings.GetAsync(AdminQueueSettings.ApiFailWindowMinutes, ct);
        var minCalls = await settings.GetAsync(AdminQueueSettings.ApiFailMinCalls, ct);
        var percent = await settings.GetAsync(AdminQueueSettings.ApiFailPercent, ct);
        var rows = await db.QueryAsync<CallRow>(
            "SELECT (key_id IS NULL AND error LIKE 'site%') AS Site, COUNT(*) AS Total, COALESCE(SUM(status IN @failed), 0) AS Failed "
                + "FROM api_calls WHERE utc >= @since GROUP BY Site",
            new { since = nowUtc.AddMinutes(-window), failed = FailedStatuses },
            ct: ct
        );
        foreach (var r in rows)
        {
            var total = (int)Math.Min(r.Total, int.MaxValue);
            var failed = (int)r.Failed;
            if (QueueRules.CallFailures(total, failed, minCalls, percent) is not { } level)
                continue;
            var site = r.Site == 1;
            items.Add(
                new(
                    site ? "sources.site" : "sources.api",
                    Group,
                    level,
                    site ? "Queue.Sources.Site.Failing" : "Queue.Sources.Api.Failing",
                    [QueueCounts.N(QueueRules.Percent(failed, total)), QueueCounts.N(total), QueueCounts.N(window)],
                    1,
                    null,
                    "/admin/usage",
                    "Queue.Action.Open"
                )
            );
        }
        return items;
    }
}

/// <summary>Redeems that failed in the recent window (<c>gift_code_redemptions</c> through <c>ix_gift_code_redemptions_updated</c>).</summary>
public sealed class RedeemQueueSource(IMySqlDb db, ISettings settings) : INeedsYouSource
{
    public string Group => "redeem";

    private sealed class Row
    {
        public string Status { get; set; } = "";
        public long N { get; set; }
    }

    public async Task<IReadOnlyList<NeedsYouItem>> ListAsync(DateTime nowUtc, CancellationToken ct)
    {
        var hours = await settings.GetAsync(AdminQueueSettings.RedeemWindowHours, ct);
        var rows = await db.QueryAsync<Row>(
            "SELECT status AS Status, COUNT(*) AS N FROM gift_code_redemptions WHERE updated_utc >= @since GROUP BY status",
            new { since = nowUtc.AddHours(-hours) },
            ct: ct
        );
        // Waiting rows (queued) are work left, not attempts; a redeem failed when the game or the site refused it.
        var attempts = (int)rows.Where(r => r.Status != "queued").Sum(r => r.N);
        var failed = (int)rows.Where(r => r.Status is "failed" or "rejected").Sum(r => r.N);
        var level = QueueRules.Redeem(failed, attempts, await settings.GetAsync(AdminQueueSettings.RedeemFailMin, ct), await settings.GetAsync(AdminQueueSettings.RedeemFailPercent, ct));
        return level is not { } l
            ? []
            : [new("redeem.failed", Group, l, "Queue.Redeem.Failed", [QueueCounts.N(failed), QueueCounts.N(hours), QueueCounts.N(QueueRules.Percent(failed, attempts))], failed, null, "/admin/gift-redeem", "Queue.Action.Open")];
    }
}

/// <summary>Verification attempts that wait for the owner to look (<c>verification_attempts</c>, <c>ix_va_status</c>). Counts only, no player data.</summary>
public sealed class ReviewQueueSource(IMySqlDb db, ISettings settings) : INeedsYouSource
{
    public string Group => "review";

    public async Task<IReadOnlyList<NeedsYouItem>> ListAsync(DateTime nowUtc, CancellationToken ct)
    {
        var (count, oldest) = await QueueCounts.OldestAsync(
            db,
            "SELECT created_utc AS created FROM verification_attempts WHERE status = 'review' ORDER BY created_utc",
            ct
        );
        if (count == 0)
            return [];
        var severity = QueueRules.Review(oldest, nowUtc, await settings.GetAsync(AdminQueueSettings.ReviewWarnHours, ct));
        return [new("review.attempts", Group, severity, "Queue.Review.Attempts", [QueueCounts.N(count)], count, oldest, "/admin/claims", "Queue.Action.Review")];
    }
}
