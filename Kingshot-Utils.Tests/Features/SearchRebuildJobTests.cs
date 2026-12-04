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
        public Func<Task>? PageHook { get; set; }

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
                if (PageHook is { } hook)
                    await hook();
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

    private static (SearchRebuildJob Job, GatedDb Db) Job(SiteFactory f, int batchSize, Kingshot_Utils.Jobs.JobStatus? status = null)
    {
        var db = new GatedDb(f.Services.GetRequiredService<IMySqlDb>());
        var job = new SearchRebuildJob(
            f.Services.GetRequiredService<SearchIndex>(),
            new StoredResourceStore(db),
            db,
            TimeProvider.System,
            jobStatus: status
        )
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
        var idlePage = await (await admin.GetAsync("/admin/crawler")).Content.ReadAsStringAsync();
        Assert.Contains("data-rebuild-status=\"idle\"", idlePage);
        Assert.Empty(RenderedForm.With(idlePage, "/admin/crawler/rebuild-search/stop"));

        // The rebuild is held at its first page: the request must not wait for it. The page's own button posts it.
        var started = await RenderedForm.One(idlePage, "/admin/crawler/rebuild-search").SubmitAsync(admin, "/admin/crawler").WaitAsync(Patience);
        Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
        Assert.Equal("/admin/crawler?done=rebuilding", started.Headers.Location!.OriginalString);

        var page = await (await admin.GetAsync("/admin/crawler?done=rebuilding")).Content.ReadAsStringAsync();
        Assert.Contains("data-admin-done=\"rebuilding\"", page);
        Assert.Contains("data-rebuild-status=\"running\"", page);
        Assert.Matches(new System.Text.RegularExpressions.Regex("<button[^>]*disabled=\"disabled\"[^>]*>Rebuild search index</button>"), page);
        var runningStop = RenderedForm.One(page, "/admin/crawler/rebuild-search/stop");
        Assert.True(runningStop.InsideConfirm, "stopping the rebuild must ask first");
        Assert.Equal(["__RequestVerificationToken"], runningStop.Names);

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
        Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex("<button[^>]*disabled=\"disabled\"[^>]*>Rebuild search index</button>"), after);
    }

    /// <summary>Stores alliance copies and player copies without indexing them.</summary>
    private static async Task StoreMixedUnindexed(SiteFactory f, int alliances, int players)
    {
        await StoreUnindexed(f, alliances);
        var plain = new StoredResourceStore(f.Services.GetRequiredService<IMySqlDb>());
        var json = Fixture("player_full.json");
        for (var i = 0; i < players; i++)
            await plain.SaveAsync(new StoredCopy($"player:{1000 + i}", json, MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));
    }

    private static async Task<bool> WaitForAsync(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < until)
        {
            if (await condition())
                return true;
            await Task.Delay(50);
        }

        return false;
    }

    [Fact]
    public async Task Parallel_rebuild_indexes_the_same_as_one_worker()
    {
        using var f = new SiteFactory();
        await StoreMixedUnindexed(f, 25, 25);
        var index = f.Services.GetRequiredService<SearchIndex>();
        var sql = f.Services.GetRequiredService<IMySqlDb>();

        var (job, db) = Job(f, batchSize: 4);
        db.Gate.SetResult();
        job.Workers = 1;
        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience);
        var single = await index.CountsAsync();
        var singleRows = await Rows(sql);
        Assert.Equal(SearchRebuildState.Done, (await job.StatusAsync()).State);
        Assert.Equal(50, (await job.StatusAsync()).Processed);
        Assert.True(single.Players > 0);
        Assert.True(single.Alliances > 0);

        await sql.ExecuteAsync("DELETE FROM search_players");
        await sql.ExecuteAsync("DELETE FROM search_alliances");
        job.Workers = 4;
        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience);

        var s = await job.StatusAsync();
        Assert.Equal(SearchRebuildState.Done, s.State);
        Assert.Equal(50, s.Processed);
        Assert.Equal(50, s.Total);
        Assert.Equal(single, await index.CountsAsync());
        Assert.Equal(singleRows, await Rows(sql));
    }

    private static async Task<IReadOnlyList<string>> Rows(IMySqlDb sql)
    {
        var players = await sql.QueryAsync<string>(
            "SELECT CONCAT_WS('|', governor_id, uid, nick_name, kid, alliance_tag, power) FROM search_players ORDER BY governor_id"
        );
        var alliances = await sql.QueryAsync<string>(
            "SELECT CONCAT_WS('|', kid, tag, aid, name, power, member_count) FROM search_alliances ORDER BY kid, tag"
        );
        return players.Concat(alliances).ToList();
    }

    /// <summary>The real database, except that writing a player named "RosterName" (from an alliance roster) takes a while.</summary>
    private sealed class SlowRosterDb(IMySqlDb inner) : IMySqlDb
    {
        public async Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default)
        {
            if (sql.StartsWith("INSERT INTO search_players", StringComparison.Ordinal)
                && param is Dapper.DynamicParameters p
                && p.Get<string>("n0") == "RosterName")
                await Task.Delay(400, ct);
            return await inner.ExecuteAsync(sql, param, ct);
        }

        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            inner.QueryAsync<T>(sql, param, readOnly, ct);

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) =>
            inner.ExecuteScalarAsync<T>(sql, param, ct);

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            inner.QuerySingleOrDefaultAsync<T>(sql, param, readOnly, ct);

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
            inner.InTransactionAsync(work, ct);

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => inner.OpenAsync(readOnly, ct);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public async Task Parallel_rebuild_keeps_the_player_record_over_an_alliance_roster(int workers)
    {
        using var f = new SiteFactory();
        var plain = new StoredResourceStore(f.Services.GetRequiredService<IMySqlDb>());
        await StoreUnindexed(f, 0); // waits for the startup backfill
        const long gid = 777001;
        var roster =
            $$"""{"ok":true,"aid":1,"kid":1241,"tag":"OLD","alliance":{"aid":1,"name":"Old","abbr":"OLD","kid":1241,"power":5,"count":1},"members":[{"uid":9001,"governor_id":{{gid}},"nick_name":"RosterName","power":111,"kid":1241}]}""";
        var player =
            $$$$"""{"ok":true,"uid":9001,"governor_id":{{{{gid}}}},"player":{"uid":9001,"governor_id":{{{{gid}}}},"nick_name":"PlayerName","kid":1241,"power":999,"alliance":{"aid":2,"abbr":"NEW","name":"New"}}}""";
        await plain.SaveAsync(new StoredCopy("alliance:1241:OLD", roster, MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));
        await plain.SaveAsync(new StoredCopy($"player:{gid}", player, MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));

        var sql = f.Services.GetRequiredService<IMySqlDb>();
        var slowIndex = new SearchIndex(new SlowRosterDb(sql), TimeProvider.System);
        var gated = new GatedDb(sql);
        gated.Gate.SetResult();
        var job = new SearchRebuildJob(slowIndex, new StoredResourceStore(gated), gated, TimeProvider.System) { BatchSize = 4, Workers = workers };
        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience);

        Assert.Equal(SearchRebuildState.Done, (await job.StatusAsync()).State);
        var row = await sql.QuerySingleOrDefaultAsync<string>(
            $"SELECT CONCAT_WS('|', nick_name, power, alliance_tag) FROM search_players WHERE governor_id = {gid}"
        );
        Assert.Equal("PlayerName|999|NEW", row);
    }

    private static Kingshot_Utils.Jobs.JobStatus Status(SiteFactory f) =>
        new(f.Services.GetRequiredService<IMySqlDb>(), TimeProvider.System);

    [Fact]
    public async Task Job_status_shows_running_while_it_works_then_idle_with_a_success_and_no_next_run()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        await StoreUnindexed(f, 3);
        var status = Status(f);
        var (job, db) = Job(f, batchSize: 2, status);

        Assert.True(await job.TryStartAsync());
        var running = Assert.Single(await status.AllAsync());
        Assert.Equal("search-rebuild", running.Job);
        Assert.Equal(Kingshot_Utils.Jobs.JobState.Running, running.State);

        db.Gate.SetResult();
        await job.Completion.WaitAsync(Patience);

        var done = Assert.Single(await status.AllAsync());
        Assert.Equal(Kingshot_Utils.Jobs.JobState.Idle, done.State);
        Assert.NotNull(done.LastSuccessUtc);
        Assert.Null(done.NextRunUtc); // on demand
        Assert.Null(done.LastError);
    }

    [Fact]
    public async Task Job_status_shows_failed_with_the_error_when_the_rebuild_fails()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        await StoreUnindexed(f, 1);
        var status = Status(f);
        var (job, db) = Job(f, batchSize: 2, status);
        db.Fail = new InvalidOperationException("the database went away");
        db.Gate.SetResult();

        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience);

        var row = Assert.Single(await status.AllAsync());
        Assert.Equal(Kingshot_Utils.Jobs.JobState.Failed, row.State);
        Assert.Equal("the database went away", row.LastError);
    }

    [Fact]
    public async Task Job_status_shows_a_stopped_rebuild_as_idle_with_a_note()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        await StoreUnindexed(f, 40);
        var status = Status(f);
        var (job, db) = Job(f, batchSize: 2, status);
        job.Workers = 2;
        db.PageHook = () => Task.Delay(300);
        db.Gate.SetResult();

        Assert.True(await job.TryStartAsync());
        Assert.True(await WaitForAsync(async () => (await job.StatusAsync()).Processed > 0));
        Assert.True(await job.RequestStopAsync());
        await job.Completion.WaitAsync(Patience);

        var row = Assert.Single(await status.AllAsync());
        Assert.Equal(Kingshot_Utils.Jobs.JobState.Idle, row.State);
        Assert.Equal("Stopped by the owner.", row.LastError);
        Assert.Null(row.LastSuccessUtc);
    }

    [Fact]
    public async Task Stop_ends_a_running_rebuild_as_stopped()
    {
        using var f = new SiteFactory();
        await StoreUnindexed(f, 40);
        var (job, db) = Job(f, batchSize: 2);
        job.Workers = 2;
        db.PageHook = () => Task.Delay(300); // a slow store: about six seconds for the whole run
        db.Gate.SetResult();

        Assert.True(await job.TryStartAsync());
        Assert.True(await WaitForAsync(async () => (await job.StatusAsync()).Processed > 0));
        Assert.True(await job.RequestStopAsync());
        await job.Completion.WaitAsync(Patience);

        var s = await job.StatusAsync();
        Assert.Equal(SearchRebuildState.Stopped, s.State);
        Assert.True(s.Processed < s.Total, $"{s.Processed} of {s.Total}");
        Assert.Null(s.Error);
        Assert.NotNull(s.FinishedUtc);
        Assert.False(await job.RequestStopAsync()); // nothing left to stop

        db.PageHook = null; // the lease is released: a new Start is accepted, and the stop flag does not carry over
        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience);
        var again = await job.StatusAsync();
        Assert.Equal(SearchRebuildState.Done, again.State);
        Assert.Equal(40, again.Processed);
    }

    [Fact]
    public async Task More_workers_than_copies_and_an_empty_store_finish()
    {
        using var f = new SiteFactory();
        var (job, db) = Job(f, batchSize: 5);
        db.Gate.SetResult();
        job.Workers = 4;

        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience);
        var empty = await job.StatusAsync();
        Assert.Equal(SearchRebuildState.Done, empty.State);
        Assert.Equal(0, empty.Processed);
        Assert.Equal(0, empty.Total);

        await StoreUnindexed(f, 2);
        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience);
        var few = await job.StatusAsync();
        Assert.Equal(SearchRebuildState.Done, few.State);
        Assert.Equal(2, few.Processed);
        Assert.Equal(2, few.Total);
    }

    [Fact]
    public async Task Refuses_while_a_data_reset_runs()
    {
        using var f = new SiteFactory();
        var sql = f.Services.GetRequiredService<IMySqlDb>();
        var (job, db) = Job(f, batchSize: 5);
        db.Gate.SetResult();
        await sql.ExecuteAsync(
            "UPDATE data_reset_state SET state = 'Running', lease_token = 'abc', lease_until_utc = UTC_TIMESTAMP(6) + INTERVAL 1 HOUR WHERE id = 1");

        Assert.False(await job.TryStartAsync());
        Assert.Equal(SearchRebuildState.Idle, (await job.StatusAsync()).State);

        await sql.ExecuteAsync("UPDATE data_reset_state SET state = 'Done', lease_token = NULL, lease_until_utc = NULL WHERE id = 1");
        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience);
    }

    [Fact]
    public async Task Workers_setting_is_saved_and_validated()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>();
        Assert.Equal(4, (await settings.GetAsync()).SearchRebuildWorkers);

        Dictionary<string, string> Form(string workers) =>
            new()
            {
                ["scope"] = "All",
                ["kingdoms"] = "",
                ["intervalHours"] = "6",
                ["priorityAfterFetchHours"] = "336",
                ["priorityAfterOverdueHours"] = "24",
                ["maxCallsPerDay"] = "3000",
                ["maxCallsPerMinute"] = "30",
                ["tickSeconds"] = "20",
                ["alliancesPerKingdom"] = "50",
                ["kingdomPageSize"] = "24",
                ["parallelism"] = "4",
                ["retryMinutes"] = "5",
                ["searchMinChars"] = "3",
                ["searchMaxResults"] = "40",
                ["searchSuggestResults"] = "8",
                ["searchRebuildWorkers"] = workers,
            };

        foreach (var bad in new[] { "0", "17" })
        {
            var res = await admin.PostFormAsync("/admin/crawler", "/admin/crawler/settings", Form(bad));
            // The page's usual answer to a bad value: the form again with the error named, nothing saved.
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Contains("data-admin-errors=\"Workers\"", await res.Content.ReadAsStringAsync());
            Assert.Equal(4, (await settings.GetAsync()).SearchRebuildWorkers);
        }

        var ok = await admin.PostFormAsync("/admin/crawler", "/admin/crawler/settings", Form("8"));
        Assert.Contains("done=saved", ok.Headers.Location!.OriginalString);
        Assert.Equal(8, (await settings.GetAsync()).SearchRebuildWorkers);
        Assert.Contains("name=\"searchRebuildWorkers\"", await (await admin.GetAsync("/admin/crawler")).Content.ReadAsStringAsync());

        // The job reads the setting when it starts.
        var job = new SearchRebuildJob(
            f.Services.GetRequiredService<SearchIndex>(),
            f.Services.GetRequiredService<StoredResourceStore>(),
            f.Services.GetRequiredService<IMySqlDb>(),
            TimeProvider.System,
            settings: settings
        );
        Assert.True(await job.TryStartAsync());
        await job.Completion.WaitAsync(Patience);
        Assert.Equal(SearchRebuildState.Done, (await job.StatusAsync()).State);
    }

    [Fact]
    public async Task Status_reports_rate_and_eta_while_running()
    {
        using var f = new SiteFactory();
        var sql = f.Services.GetRequiredService<IMySqlDb>();
        var admin = await AdminSession.SignedInAsync(f);
        var job = f.Services.GetRequiredService<SearchRebuildJob>();

        // Nothing read yet: no rate and no estimate.
        await sql.ExecuteAsync(
            """
            UPDATE search_rebuild_state SET state = 'Running', processed = 0, total = 100, started_utc = UTC_TIMESTAMP(6) - INTERVAL 10 MINUTE,
                lease_token = 'abc', lease_until_utc = UTC_TIMESTAMP(6) + INTERVAL 1 HOUR WHERE id = 1
            """);
        var none = await job.StatusAsync();
        Assert.Null(none.RatePerMinute);
        Assert.Null(none.EtaUtc);

        // 50 of 100 in ten minutes: five a minute, ten minutes to go.
        await sql.ExecuteAsync("UPDATE search_rebuild_state SET processed = 50 WHERE id = 1");
        var s = await job.StatusAsync();
        Assert.InRange(s.RatePerMinute!.Value, 4.8, 5.2);
        Assert.InRange((s.EtaUtc!.Value - DateTimeOffset.UtcNow).TotalMinutes, 9.0, 11.0);

        using (var json = JsonDocument.Parse(await (await admin.GetAsync("/admin/crawler/rebuild-status")).Content.ReadAsStringAsync()))
        {
            Assert.Equal("running", json.RootElement.GetProperty("state").GetString());
            Assert.InRange(json.RootElement.GetProperty("ratePerMinute").GetDouble(), 4.8, 5.2);
            Assert.NotEqual(JsonValueKind.Null, json.RootElement.GetProperty("etaUtc").ValueKind);
        }

        var page = await (await admin.GetAsync("/admin/crawler")).Content.ReadAsStringAsync();
        Assert.Contains("data-rebuild-rate", page);
        Assert.Contains("data-rebuild-stop", page); // the Stop button shows while running

        // Stopping through the page when it is running, and when it is not.
        var stopForm = RenderedForm.One(page, "/admin/crawler/rebuild-search/stop");
        Assert.True(stopForm.InsideConfirm, "stopping the rebuild must ask first");
        var stop = await stopForm.SubmitAsync(admin, "/admin/crawler");
        Assert.Equal("/admin/crawler?done=stopping", stop.Headers.Location!.OriginalString);
        Assert.Equal(1, await sql.ExecuteScalarAsync<int>("SELECT stop_requested FROM search_rebuild_state WHERE id = 1"));

        await sql.ExecuteAsync("UPDATE search_rebuild_state SET state = 'Idle', lease_token = NULL, lease_until_utc = NULL, stop_requested = 0 WHERE id = 1");
        var idle = await admin.PostFormAsync("/admin/crawler", "/admin/crawler/rebuild-search/stop", []);
        Assert.Equal("/admin/crawler?done=notrunning", idle.Headers.Location!.OriginalString);
        Assert.DoesNotContain("data-rebuild-stop", await (await admin.GetAsync("/admin/crawler")).Content.ReadAsStringAsync());
    }
}
