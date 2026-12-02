using Kingshot_Utils.Data;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Jobs;

public class JobStatusTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    private sealed class ThrowingDb : IMySqlDb
    {
        private static InvalidOperationException Down() => new("the database is down");

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => throw Down();

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => throw Down();

        public Task<IReadOnlyList<T>> QueryAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => throw Down();

        public Task<T?> QuerySingleOrDefaultAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => throw Down();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) => throw Down();

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw Down();
    }

    private static JobStatus Recorder(IMySqlDb db, FakeTimeProvider time) => new(db, time, NullLogger<JobStatus>.Instance);

    [Fact]
    public async Task Start_success_fail_success_keeps_the_last_success_and_clears_the_error()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var time = new FakeTimeProvider(T0);
        var status = Recorder(f.Services.GetRequiredService<IMySqlDb>(), time);

        await status.StartedAsync("crawler");
        var running = Assert.Single(await status.AllAsync());
        Assert.Equal(JobState.Running, running.State);
        Assert.Equal(T0, running.StartedUtc);
        Assert.Null(running.LastSuccessUtc);

        time.Advance(TimeSpan.FromMinutes(1));
        await status.SucceededAsync("crawler", T0.AddMinutes(2), 7);
        var done = Assert.Single(await status.AllAsync());
        Assert.Equal(JobState.Idle, done.State);
        Assert.Equal(T0.AddMinutes(1), done.LastSuccessUtc);
        Assert.Equal(T0.AddMinutes(2), done.NextRunUtc);
        Assert.Equal(7, done.Backlog);

        time.Advance(TimeSpan.FromMinutes(1));
        await status.FailedAsync("crawler", new InvalidOperationException("upstream said no"), T0.AddMinutes(3));
        var failed = Assert.Single(await status.AllAsync());
        Assert.Equal(JobState.Failed, failed.State);
        Assert.Equal("upstream said no", failed.LastError);
        Assert.Equal(T0.AddMinutes(2), failed.LastErrorUtc);
        Assert.Equal(T0.AddMinutes(1), failed.LastSuccessUtc);

        time.Advance(TimeSpan.FromMinutes(1));
        await status.SucceededAsync("crawler", null, null);
        var recovered = Assert.Single(await status.AllAsync());
        Assert.Equal(JobState.Idle, recovered.State);
        Assert.Null(recovered.LastError);
        Assert.Null(recovered.LastErrorUtc);
        Assert.Equal(T0.AddMinutes(3), recovered.LastSuccessUtc);
    }

    [Fact]
    public async Task Paused_and_off_keep_what_the_job_reported_before()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var time = new FakeTimeProvider(T0);
        var status = Recorder(f.Services.GetRequiredService<IMySqlDb>(), time);
        await status.SucceededAsync("gift-redeem", null, 3);

        time.Advance(TimeSpan.FromMinutes(1));
        await status.SetStateAsync("gift-redeem", JobState.Paused, null, 3);
        var paused = Assert.Single(await status.AllAsync());
        Assert.Equal(JobState.Paused, paused.State);
        Assert.Equal(T0, paused.LastSuccessUtc);

        await status.SetStateAsync("gift-redeem", JobState.Off, null, null);
        Assert.Equal(JobState.Off, Assert.Single(await status.AllAsync()).State);
    }

    [Fact]
    public void A_row_that_has_not_reported_for_longer_than_the_stall_time_is_stalled()
    {
        var stall = TimeSpan.FromMinutes(30);
        JobStatusRow Row(JobState state) => new("crawler", state, T0, null, null, null, null, null, T0);

        Assert.False(Row(JobState.Running).IsStalled(T0.AddMinutes(29), stall));
        Assert.True(Row(JobState.Running).IsStalled(T0.AddMinutes(31), stall));
        Assert.True(Row(JobState.Idle).IsStalled(T0.AddMinutes(31), stall));
        // Paused, off and failed say so on their own; a quiet row there is not a stall.
        Assert.False(Row(JobState.Paused).IsStalled(T0.AddMinutes(600), stall));
        Assert.False(Row(JobState.Off).IsStalled(T0.AddMinutes(600), stall));
        Assert.False(Row(JobState.Failed).IsStalled(T0.AddMinutes(600), stall));
    }

    [Fact]
    public async Task A_run_that_crashed_stays_running_until_it_is_stalled_and_the_next_start_overwrites_it()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var time = new FakeTimeProvider(T0);
        var status = Recorder(f.Services.GetRequiredService<IMySqlDb>(), time);

        await status.StartedAsync("crawler"); // ... and the process dies here
        time.Advance(TimeSpan.FromMinutes(45));
        var crashed = Assert.Single(await status.AllAsync());
        Assert.Equal(JobState.Running, crashed.State);
        Assert.True(crashed.IsStalled(time.GetUtcNow(), TimeSpan.FromMinutes(30)));

        await status.StartedAsync("crawler"); // the next node to lead starts again
        var restarted = Assert.Single(await status.AllAsync());
        Assert.Equal(time.GetUtcNow(), restarted.StartedUtc);
        Assert.False(restarted.IsStalled(time.GetUtcNow(), TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public async Task Another_recorder_on_the_same_database_sees_the_status()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var time = new FakeTimeProvider(T0);

        await Recorder(db, time).FailedAsync("gift-codes", "source down", null);

        var seen = Assert.Single(await Recorder(db, time).AllAsync());
        Assert.Equal("gift-codes", seen.Job);
        Assert.Equal(JobState.Failed, seen.State);
        Assert.Equal("source down", seen.LastError);
    }

    [Fact]
    public async Task A_database_that_is_down_never_throws_into_the_job()
    {
        var status = Recorder(new ThrowingDb(), new FakeTimeProvider(T0));

        await status.StartedAsync("crawler");
        await status.SucceededAsync("crawler", null, null);
        await status.FailedAsync("crawler", new Exception("x"), null);
        await status.SetStateAsync("crawler", JobState.Paused, null, null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => status.AllAsync()); // reads say so; the Overview handles it
    }

    [Fact]
    public async Task A_long_error_is_cut_to_500_characters()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var status = Recorder(f.Services.GetRequiredService<IMySqlDb>(), new FakeTimeProvider(T0));

        await status.FailedAsync("crawler", new string('x', 5000), null);

        Assert.Equal(500, Assert.Single(await status.AllAsync()).LastError!.Length);
    }

    [Theory]
    [InlineData("GET https://api.example.com/p?key=SECRET123&page=2 failed", "SECRET123")]
    [InlineData("call failed: Bearer abc.def.ghi", "abc.def.ghi")]
    [InlineData("Unable to connect: Server=db.internal;Port=3306;User ID=root;Password=hunter2", "hunter2")]
    [InlineData("Unable to connect: Server=db.internal;Port=3306;User ID=root;Password=hunter2", "db.internal")]
    [InlineData("Unable to connect: Server=db.internal;Port=3306;User=appuser;Password=hunter2", "appuser")]
    [InlineData("Unable to connect: Server=db.internal;Username=appuser;Password=hunter2", "appuser")]
    [InlineData("proxy http://gate-user:p4ssw0rd@proxy.internal:8080 refused the connection", "p4ssw0rd")]
    [InlineData("proxy http://gate-user:p4ssw0rd@proxy.internal:8080 refused the connection", "gate-user")]
    [InlineData("request failed: Authorization: Basic dXNlcjpwYXNz", "dXNlcjpwYXNz")]
    [InlineData("sent Basic dXNlcjEyMzpwYXNz and got 401", "dXNlcjEyMzpwYXNz")]
    [InlineData("""response {"apiKey":"SECRETVALUE","page":2}""", "SECRETVALUE")]
    [InlineData("headers: X-Api-Key: SECRETVALUE", "SECRETVALUE")]
    public async Task Secrets_are_removed_from_the_error(string error, string secret)
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var status = Recorder(f.Services.GetRequiredService<IMySqlDb>(), new FakeTimeProvider(T0));

        await status.FailedAsync("crawler", new InvalidOperationException(error), null);

        var stored = Assert.Single(await status.AllAsync()).LastError!;
        Assert.DoesNotContain(secret, stored);
        Assert.False(string.IsNullOrWhiteSpace(stored));
    }

    [Fact]
    public void Redaction_leaves_ordinary_text_alone()
    {
        Assert.Equal("Basic authentication failed for the source", JobStatus.Clean("Basic authentication failed for the source"));
        Assert.Equal("MightPulse said: rate limited (429)", JobStatus.Clean("MightPulse said: rate limited (429)"));
    }

    [Fact]
    public async Task A_redacted_error_is_cut_after_redaction_so_a_secret_cannot_straddle_the_cut()
    {
        var error = new string('x', 490) + " key=SECRETSECRETSECRET";

        var stored = JobStatus.Clean(error)!;

        Assert.DoesNotContain("SECRET", stored);
        Assert.True(stored.Length <= 500);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_pause_made_while_a_run_is_in_flight_stays_paused_after_it_succeeds_or_fails()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var time = new FakeTimeProvider(T0);
        var status = Recorder(f.Services.GetRequiredService<IMySqlDb>(), time);

        await status.StartedAsync("crawler");
        await status.SetStateAsync("crawler", JobState.Paused, null, null); // the owner clicks Pause mid-run
        time.Advance(TimeSpan.FromSeconds(10));
        await status.SucceededAsync("crawler", T0.AddMinutes(1), 4);
        var afterSuccess = Assert.Single(await status.AllAsync());
        Assert.Equal(JobState.Paused, afterSuccess.State);
        Assert.Equal(T0.AddSeconds(10), afterSuccess.LastSuccessUtc); // the run's result is still recorded
        Assert.Equal(4, afterSuccess.Backlog);

        await status.FailedAsync("crawler", "boom", null);
        var afterFailure = Assert.Single(await status.AllAsync());
        Assert.Equal(JobState.Paused, afterFailure.State);
        Assert.Equal("boom", afterFailure.LastError);
        Assert.Equal(T0.AddSeconds(10), afterFailure.LastErrorUtc);

        // A run that really starts again replaces the pause, and then reports normally.
        await status.StartedAsync("crawler");
        Assert.Equal(JobState.Running, Assert.Single(await status.AllAsync()).State);
        await status.SucceededAsync("crawler", null, null);
        Assert.Equal(JobState.Idle, Assert.Single(await status.AllAsync()).State);
        await status.StartedAsync("crawler");
        await status.FailedAsync("crawler", "boom again", null);
        Assert.Equal(JobState.Failed, Assert.Single(await status.AllAsync()).State);
    }

    [Fact]
    public async Task A_heartbeat_refreshes_the_time_and_next_run_but_never_replaces_a_failed_run()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var time = new FakeTimeProvider(T0);
        var status = Recorder(f.Services.GetRequiredService<IMySqlDb>(), time);
        await status.SucceededAsync("gift-codes", T0.AddHours(1), null);
        time.Advance(TimeSpan.FromMinutes(5));
        await status.FailedAsync("gift-codes", "every source failed", T0.AddHours(1));

        time.Advance(TimeSpan.FromMinutes(1));
        await status.HeartbeatAsync("gift-codes", T0.AddHours(2), 3);

        var row = Assert.Single(await status.AllAsync());
        Assert.Equal(JobState.Failed, row.State);
        Assert.Equal("every source failed", row.LastError);
        Assert.Equal(T0, row.LastSuccessUtc);
        Assert.Equal(T0.AddHours(2), row.NextRunUtc);
        Assert.Equal(3, row.Backlog);
        Assert.Equal(time.GetUtcNow(), row.UpdatedUtc);

        await status.SucceededAsync("gift-codes", T0.AddHours(3), null);
        Assert.Equal(JobState.Idle, Assert.Single(await status.AllAsync()).State);
    }

    [Fact]
    public async Task A_heartbeat_turns_running_paused_and_off_into_idle_and_creates_a_missing_row()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var time = new FakeTimeProvider(T0);
        var status = Recorder(f.Services.GetRequiredService<IMySqlDb>(), time);

        await status.HeartbeatAsync("roster-sync", T0.AddHours(1), null);
        Assert.Equal(JobState.Idle, Assert.Single(await status.AllAsync()).State);

        foreach (var before in new[] { JobState.Paused, JobState.Off })
        {
            await status.SetStateAsync("roster-sync", before, null, null);
            await status.HeartbeatAsync("roster-sync", T0.AddHours(1), null);
            Assert.Equal(JobState.Idle, Assert.Single(await status.AllAsync()).State);
        }

        await status.StartedAsync("roster-sync");
        await status.HeartbeatAsync("roster-sync", T0.AddHours(1), null);
        Assert.Equal(JobState.Idle, Assert.Single(await status.AllAsync()).State);
    }

    [Fact]
    public async Task Off_unless_paused_records_off_but_keeps_an_owner_pause_in_one_statement()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var time = new FakeTimeProvider(T0);
        var status = Recorder(f.Services.GetRequiredService<IMySqlDb>(), time);

        await status.SetOffUnlessPausedAsync("crawler"); // creates a missing row
        Assert.Equal(JobState.Off, Assert.Single(await status.AllAsync()).State);

        await status.SetStateAsync("crawler", JobState.Paused, null, null);
        time.Advance(TimeSpan.FromMinutes(1));
        await status.SetOffUnlessPausedAsync("crawler");
        var kept = Assert.Single(await status.AllAsync());
        Assert.Equal(JobState.Paused, kept.State);
        Assert.Equal(time.GetUtcNow(), kept.UpdatedUtc); // still a heartbeat

        foreach (var before in new[] { JobState.Idle, JobState.Running, JobState.Failed })
        {
            await status.SetStateAsync("crawler", before, null, null);
            await status.SetOffUnlessPausedAsync("crawler");
            Assert.Equal(JobState.Off, Assert.Single(await status.AllAsync()).State);
        }
    }

    [Fact]
    public void Stall_setting_defaults_to_30_minutes_within_5_to_1440()
    {
        Assert.Equal(30, new SiteSettings().JobStallMinutes);
        Assert.Equal(5, SiteSettings.MinJobStallMinutes);
        Assert.Equal(1440, SiteSettings.MaxJobStallMinutes);
    }
}
