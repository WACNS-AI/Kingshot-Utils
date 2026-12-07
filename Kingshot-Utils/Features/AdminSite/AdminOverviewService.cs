using Kingshot_Utils.Crawler;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>
/// Gathers the nine Overview checks (and the Background jobs panel), one after another, from in-memory state and cheap counts only. A check that fails
/// becomes "Could not be checked" and the rest still run. Never calls the MightPulse usage endpoint, and never
/// CrawlerJob.StatsAsync (which groups the whole crawl queue).
/// </summary>
public sealed class AdminOverviewService(
    AdminOverviewStore store,
    ApiKeyPool pool,
    ApiKeyStore keyStore,
    GiftRedeemService redeem,
    IRedeemExits exits,
    CrawlerJob crawler,
    JobStatus jobStatus,
    ISiteSettingsService settings,
    INeedsYouService queue,
    ISettings catalog,
    TimeProvider time,
    ILogger<AdminOverviewService> logger
)
{
    public async Task<AdminOverview> GetAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        var now = time.GetUtcNow();
        var nowUtc = now.UtcDateTime;
        var items = new List<AttentionItem>();
        Task<IReadOnlyList<ApiKeyHealth>>? keys = null;
        Task<RedeemState>? redeemState = null; // read once: the redeem tile and the jobs panel both need it

        // With the queue on, the Needs you card carries claims and codes; the two tiles come back only when the queue is off.
        var queueOn = await catalog.GetAsync(AdminQueueSettings.Enabled, ct);
        if (!queueOn)
        {
            items.Add(await RunAsync("claims", "/admin/claims", async () => AttentionRules.Claims(await store.OpenClaimCountAsync(ct))));
            items.Add(await RunAsync("codes", "/admin/gift-codes", async () => AttentionRules.Codes(await store.PendingCodeCountAsync(ct))));
        }
        items.Add(await RunAsync("keys", "/admin/keys", async () => AttentionRules.Keys(await (keys ??= KeysAsync(ct)), now)));
        items.Add(await RunAsync("accounts", "/admin/api-accounts", async () => AttentionRules.Accounts(await (keys ??= KeysAsync(ct)), now)));
        items.Add(
            await RunAsync(
                "redeem",
                "/admin/gift-redeem",
                async () => AttentionRules.Redeem(s.GiftRedeemEnabled, await (redeemState ??= redeem.StateAsync(ct)), nowUtc)
            )
        );
        items.Add(
            await RunAsync(
                "proxies",
                "/admin/gift-redeem/exits",
                () => Task.FromResult(AttentionRules.Proxies(s.GiftRedeemEnabled, exits.Status(s), nowUtc))
            )
        );
        items.Add(
            await RunAsync(
                "errors",
                "/admin/errors",
                async () =>
                {
                    var (count, capped) = await store.RecentErrorCountAsync(s.OverviewWindowHours, ct);
                    return AttentionRules.Errors(count, capped, s.OverviewWindowHours);
                }
            )
        );
        items.Add(
            await RunAsync(
                "crawler",
                "/admin/crawler",
                () => Task.FromResult(AttentionRules.Crawler(s.CrawlerEnabled, crawler.LastTickUtc, crawler.LastError))
            )
        );
        items.Add(await RunAsync("database", "/admin/status", async () => AttentionRules.Database(await store.PingAsync(ct))));

        var jobs = await JobsAsync();
        // The crawler already has its own tile (from this node's memory); a failed or stalled crawler row is not reported twice.
        var crawlerTileNeedsAttention = items.Any(i => i.Id == "crawler" && i.NeedsAttention);
        foreach (var row in jobs.Rows.Where(r => !(r.Job == JobNames.Crawler && crawlerTileNeedsAttention)))
            if (AttentionRules.Job(row) is { } jobItem)
                items.Add(jobItem);

        var queueResult = queueOn ? await QueueAsync() : null;
        return new AdminOverview(items, jobs, queueResult);

        async Task<NeedsYouResult?> QueueAsync()
        {
            try
            {
                return await queue.GetAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Overview could not read the Needs you queue");
                return null;
            }
        }

        async Task<JobsPanel> JobsAsync()
        {
            try
            {
                var stored = await jobStatus.AllAsync(ct);
                string? redeemPause = null;
                try
                {
                    redeemPause = (await (redeemState ??= redeem.StateAsync(ct))).PauseReason;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Overview could not read why auto-redeem is paused");
                }

                return new JobsPanel(
                    JobRows.Build(stored, now, TimeSpan.FromMinutes(s.JobStallMinutes), redeemPause, s.CrawlerTickSeconds)
                );
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Overview could not read the background job reports");
                return new JobsPanel([], Unknown: true);
            }
        }

        async Task<IReadOnlyList<ApiKeyHealth>> KeysAsync(CancellationToken token)
        {
            await pool.EnsureLoadedAsync(token);
            var inventory = await keyStore.ListAsync(token);
            var runtime = pool.Snapshot().ToDictionary(key => key.KeyId);
            return inventory.Select(key =>
            {
                var health = runtime.GetValueOrDefault(key.Id);
                return new ApiKeyHealth(
                    key.Id,
                    key.Label,
                    key.Last4,
                    key.Enabled && !key.Undecryptable && health is not null,
                    key.Invalid || health?.Invalid == true,
                    health?.BreakerOpen == true,
                    health?.BlockedUntil,
                    health?.Latest,
                    key.AccountGroup,
                    key.AccountName
                );
            }).ToList();
        }

        async Task<AttentionItem> RunAsync(string id, string href, Func<Task<AttentionItem>> check)
        {
            try
            {
                return await check();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Overview check {Id} failed", id);
                return AttentionRules.Unknown(id, href);
            }
        }
    }
}
