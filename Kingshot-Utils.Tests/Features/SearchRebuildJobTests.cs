using System.Net;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Search;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Features;

public class SearchRebuildJobTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    /// <summary>
    /// The real database, except that reading a page of stored copies first waits for <see cref="Gate"/> (and throws
    /// <see cref="Fail"/> when set), so a test can hold a rebuild mid-run or make it fail.
    /// </summary>
    private sealed class GatedDb(IMySqlDb inner) : IMySqlDb
    {
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Exception? Fail { get; set; }
        public int Pages;

        public async Task<IReadOnlyList<T>> QueryAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        )
        {
            if (sql.Contains("FROM stored_resources WHERE resource_key > @afterKey", StringComparison.Ordinal))
            {
                await Gate.Task.WaitAsync(ct);
                Interlocked.Increment(ref Pages);
                if (Fail is { } ex)
                    throw ex;
            }

            return await inner.QueryAsync<T>(sql, param, readOnly, ct);
        }

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) =>
            inner.ExecuteAsync(sql, param, ct);

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) =>
            inner.ExecuteScalarAsync<T>(sql, param, ct);

        public Task<T?> QuerySingleOrDefaultAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => inner.QuerySingleOrDefaultAsync<T>(sql, param, readOnly, ct);

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
            inner.InTransactionAsync(work, ct);

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => inner.OpenAsync(readOnly, ct);
    }

    /// <summary>Stores <paramref name="count"/> alliance copies without indexing them (copies saved before search existed).</summary>
    private static async Task StoreUnindexed(SiteFactory f, int count)
    {
        var services = f.Services;
        // Wait for the independent one-time startup backfill before inserting unindexed copies.
        var backfill = services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<SearchBackfill>().SingleOrDefault();
        if (backfill?.ExecuteTask is { } pending)
            await pending.WaitAsync(Patience);
        var plain = new StoredResourceStore(services.GetRequiredService<IMySqlDb>());
        var json = Fixture("alliance_full.json");
        for (var i = 0; i < count; i++)
            await plain.SaveAsync(new StoredCopy($"alliance:1241:A{i}", json, MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));
    }

    private static (SearchRebuildJob Job, GatedDb Db) Job(SiteFactory f, int batchSize)
    {
        var db = new GatedDb(f.Services.GetRequiredService<IMySqlDb>());
        var job = new SearchRebuildJob(f.Services.GetRequiredService<SearchIndex>(), new StoredResourceStore(db), db, TimeProvider.System)
        {
            BatchSize = batchSize,
        };
        return (job, db);
    }

    [Fact]
    public async Task Rebuild_reads_the_stored_copies_batch_by_batch_and_records_its_progress()
    {
        using var f = new SiteFactory();
        await StoreUnindexed(f, 5);
        var index = f.Services.GetRequiredService<SearchIndex>();
        Assert.Empty(await index.SearchAlliancesAsync("NAM", 25));

        var (job, db) = Job(f, batchSize: 2);
        Assert.Equal(SearchRebuildState.Idle, (await job.StatusAsync()).State);
        db.Gate.SetResult();
        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience);

        var s = await job.StatusAsync();
        Assert.Equal(SearchRebuildState.Done, s.State);
        Assert.Equal(5, s.Processed);
        Assert.Equal(5, s.Total);
        Assert.NotNull(s.StartedUtc);
        Assert.NotNull(s.FinishedUtc);
        Assert.Null(s.Error);
        Assert.Equal(4, db.Pages); // 2 + 2 + 1, then an empty page ends it
        Assert.Single(await index.SearchAlliancesAsync("NAM", 25));
    }

    [Fact]
    public async Task Only_one_rebuild_runs_at_a_time()
    {
        using var f = new SiteFactory();
        await StoreUnindexed(f, 3);
        var (job, db) = Job(f, batchSize: 2);

        Assert.True(await job.TryStartAsync());
        Assert.Equal(SearchRebuildState.Running, (await job.StatusAsync()).State);
        var (otherNode, _) = Job(f, batchSize: 2);
        Assert.Equal(SearchRebuildState.Running, (await otherNode.StatusAsync()).State);
        Assert.False(await otherNode.TryStartAsync()); // the first node is held at its first page
        Assert.False(job.Completion.IsCompleted);

        db.Gate.SetResult();
        await job.Completion.WaitAsync(Patience);
        Assert.Equal(SearchRebuildState.Done, (await job.StatusAsync()).State);
        Assert.Equal(3, (await job.StatusAsync()).Processed);

        Assert.True(await job.TryStartAsync()); // finished: it can run again
        await job.Completion.WaitAsync(Patience);
        Assert.Equal(SearchRebuildState.Done, (await job.StatusAsync()).State);
    }

    [Fact]
    public async Task A_failed_rebuild_is_recorded_not_thrown()
    {
        using var f = new SiteFactory();
        await StoreUnindexed(f, 1);
        var (job, db) = Job(f, batchSize: 2);
        db.Fail = new InvalidOperationException("the database went away");
        db.Gate.SetResult();

        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience); // completes without throwing

        var s = await job.StatusAsync();
        Assert.Equal(SearchRebuildState.Failed, s.State);
        Assert.Equal("the database went away", s.Error);
        Assert.NotNull(s.FinishedUtc);
        Assert.True(await job.TryStartAsync()); // a failure does not block the next try
        await job.Completion.WaitAsync(Patience);
    }

    [Fact]
    public async Task The_button_returns_at_once_and_the_page_shows_the_rebuild_running_then_done()
    {
        GatedDb? gated = null;
        using var f = new SiteFactory();
        f.ConfigureTestServices(services =>
            services.AddSingleton(sp =>
            {
                gated = new GatedDb(sp.GetRequiredService<IMySqlDb>());
                return new SearchRebuildJob(sp.GetRequiredService<SearchIndex>(), new StoredResourceStore(gated), gated, TimeProvider.System)
                {
                    BatchSize = 2,
                };
            })
        );
        await StoreUnindexed(f, 3);
        var admin = await AdminSession.SignedInAsync(f);
        Assert.Contains("data-rebuild-status=\"idle\"", await (await admin.GetAsync("/admin/crawler")).Content.ReadAsStringAsync());

        // The rebuild is held at its first page: the request must not wait for it.
        var started = await admin.PostFormAsync("/admin/crawler", "/admin/crawler/rebuild-search", []).WaitAsync(Patience);
        Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
        Assert.Equal("/admin/crawler?done=rebuilding", started.Headers.Location!.OriginalString);

        var page = await (await admin.GetAsync("/admin/crawler?done=rebuilding")).Content.ReadAsStringAsync();
        Assert.Contains("data-admin-done=\"rebuilding\"", page);
        Assert.Contains("data-rebuild-status=\"running\"", page);
        Assert.Contains("disabled=\"disabled\">Rebuild search index", page);

        var again = await admin.PostFormAsync("/admin/crawler", "/admin/crawler/rebuild-search", []).WaitAsync(Patience);
        Assert.Equal("/admin/crawler?done=already", again.Headers.Location!.OriginalString);

        using (var status = JsonDocument.Parse(await (await admin.GetAsync("/admin/crawler/rebuild-status")).Content.ReadAsStringAsync()))
            Assert.Equal("running", status.RootElement.GetProperty("state").GetString());

        gated!.Gate.SetResult();
        await f.Services.GetRequiredService<SearchRebuildJob>().Completion.WaitAsync(Patience);

        using (var status = JsonDocument.Parse(await (await admin.GetAsync("/admin/crawler/rebuild-status")).Content.ReadAsStringAsync()))
        {
            Assert.Equal("done", status.RootElement.GetProperty("state").GetString());
            Assert.Equal(3, status.RootElement.GetProperty("processed").GetInt64());
            Assert.Equal(3, status.RootElement.GetProperty("total").GetInt64());
        }

        var after = await (await admin.GetAsync("/admin/crawler")).Content.ReadAsStringAsync();
        Assert.Contains("data-rebuild-status=\"done\"", after);
        Assert.DoesNotContain("disabled=\"disabled\">Rebuild search index", after);
    }
}
