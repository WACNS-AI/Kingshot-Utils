using System.Net;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Diagnostics;

/// <summary>
/// Passes everything to the real database until a test flips <see cref="Mode"/>, so the site starts normally and only the
/// health query then fails or hangs.
/// </summary>
internal sealed class SwitchableDb : IMySqlDb, IDisposable
{
    /// <summary>The real database, set when the host builds its services.</summary>
    public IMySqlDb Inner { get; set; } = null!;

    public enum DbMode
    {
        Real,
        Fail,
        Hang,
    }

    public DbMode Mode { get; set; }

    private readonly CancellationTokenSource _release = new();

    /// <summary>The health probe's <c>SELECT 1</c> is now waiting inside a hanging database.</summary>
    public TaskCompletionSource HealthProbeHanging { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The hanging health probe ended because its own limit cancelled it, not because the hang was released.</summary>
    public bool HealthProbeCancelledByItsLimit { get; private set; }

    /// <summary>Ends every hang (cancelling the waiting calls) so the site can shut down at once when a test is done.</summary>
    public void ReleaseHangs() => _release.Cancel();

    public void Dispose() => _release.Dispose();

    // Fail and Hang apply to every call, as a real outage would. A hang never returns on its own: only the caller's
    // cancellation (or ReleaseHangs) ends it, so a test never depends on how long the machine takes.
    private async Task Gate(CancellationToken ct, string? sql = null)
    {
        if (Mode == DbMode.Fail)
            throw new InvalidOperationException("database is down");
        if (Mode == DbMode.Hang)
            await HangAsync(ct, sql);
    }

    /// <summary>Waits until <paramref name="ct"/> (or <see cref="ReleaseHangs"/>) cancels, then throws.</summary>
    public async Task HangAsync(CancellationToken ct, string? sql = null)
    {
        var isProbe = sql == "SELECT 1";
        if (isProbe)
            HealthProbeHanging.TrySetResult();
        using var either = CancellationTokenSource.CreateLinkedTokenSource(ct, _release.Token);
        try
        {
            await Task.Delay(Timeout.Infinite, either.Token);
        }
        catch (OperationCanceledException) when (isProbe && ct.IsCancellationRequested)
        {
            HealthProbeCancelledByItsLimit = true;
            throw;
        }
    }

    public async Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default)
    {
        await Gate(ct, sql);
        return await Inner.ExecuteScalarAsync<T>(sql, param, ct);
    }

    public async Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default)
    {
        await Gate(ct);
        return await Inner.ExecuteAsync(sql, param, ct);
    }

    public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)
    {
        await Gate(ct);
        return await Inner.QueryAsync<T>(sql, param, readOnly, ct);
    }

    public async Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default)
    {
        await Gate(ct);
        return await Inner.QuerySingleOrDefaultAsync<T>(sql, param, readOnly, ct);
    }

    public async Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default)
    {
        await Gate(ct);
        await Inner.InTransactionAsync(work, ct);
    }

    public async Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default)
    {
        await Gate(ct);
        return await Inner.OpenAsync(readOnly, ct);
    }
}

/// <summary>Settings whose cache has expired while the database hangs: every read waits, like the real service would.</summary>
internal sealed class HangingSettings(ISiteSettingsService inner, SwitchableDb db) : ISiteSettingsService
{
    public async Task<SiteSettings> GetAsync(CancellationToken ct = default)
    {
        if (db.Mode == SwitchableDb.DbMode.Hang)
            await db.HangAsync(ct);
        return await inner.GetAsync(ct);
    }

    public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => inner.SaveAsync(settings, ct);
}

public class HealthEndpointTests
{
    // No redirects: a sign-in redirect would otherwise end on the 200 sign-in page and look like a healthy answer.
    private static HttpClient Anonymous(SiteFactory f) =>
        f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task AssertHealthyAnswer(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("ok", body.GetProperty("db").GetString());
    }

    private static SiteFactory SwitchableFactory(out SwitchableDb db)
    {
        var holder = db = new SwitchableDb();
        return new SiteFactory().ConfigureTestServices(s =>
            s.AddSingleton<IMySqlDb>(sp =>
            {
                holder.Inner = new MySqlDb(sp.GetRequiredService<DbOptions>());
                return holder;
            })
        );
    }

    [Fact]
    public async Task Healthy_site_reports_commit_and_ok()
    {
        using var f = new SiteFactory().WithConfig("APP_COMMIT", "abcdef1234");

        var res = await f.CreateClient().GetAsync("/healthz");
        var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("abcdef1", body.GetProperty("commit").GetString());
        Assert.Equal("ok", body.GetProperty("db").GetString());
        Assert.Contains("no-store", res.Headers.CacheControl?.ToString());
        Assert.Equal(2, body.EnumerateObject().Count());
    }

    [Fact]
    public async Task Unset_commit_reports_unknown()
    {
        using var f = new SiteFactory().WithConfig("APP_COMMIT", null);

        var res = await f.CreateClient().GetAsync("/healthz");
        var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal("unknown", body.GetProperty("commit").GetString());
    }

    [Fact]
    public async Task Failing_database_answers_down()
    {
        using var f = SwitchableFactory(out var db);
        var client = f.CreateClient();
        db.Mode = SwitchableDb.DbMode.Fail;

        var res = await client.GetAsync("/healthz");
        var text = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Equal("down", JsonDocument.Parse(text).RootElement.GetProperty("db").GetString());
        Assert.DoesNotContain("database is down", text);
        Assert.DoesNotContain("InvalidOperation", text);
    }

    /// <summary>
    /// Drives a /healthz request against a database that never answers, on a fake clock. The answer must come only when
    /// the endpoint's own limit passes: not before it, and without waiting for the hung call. No real time is measured,
    /// so a slow machine cannot fail it.
    /// </summary>
    private static async Task AssertHangingDatabaseAnswersDownAtItsLimit(SiteFactory f, SwitchableDb db, FakeTimeProvider clock)
    {
        Assert.True(HealthEndpoint.DbLimit <= TimeSpan.FromSeconds(5), "the probe's own limit must stay short enough for a deploy check");
        var client = Anonymous(f);
        await AssertHealthyAnswer(await client.GetAsync("/healthz")); // boots the host while the database still answers
        db.Mode = SwitchableDb.DbMode.Hang;
        var patience = TimeSpan.FromSeconds(60); // only so a broken run fails instead of hanging; never part of the proof

        try
        {
            var pending = client.GetAsync("/healthz");
            await db.HealthProbeHanging.Task.WaitAsync(patience);

            clock.Advance(HealthEndpoint.DbLimit - TimeSpan.FromSeconds(1));
            Assert.False(pending.IsCompleted, "answered before its limit");

            clock.Advance(TimeSpan.FromSeconds(1));
            var res = await pending.WaitAsync(patience);

            Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
            Assert.Equal("down", JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.GetProperty("db").GetString());
            Assert.True(db.HealthProbeCancelledByItsLimit, "the answer did not come from the endpoint's own limit");
        }
        finally
        {
            db.ReleaseHangs();
        }
    }

    [Fact]
    public async Task Hanging_database_and_settings_still_answer_down_within_the_limit()
    {
        var holder = new SwitchableDb();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<TimeProvider>(clock);
            s.AddSingleton<IMySqlDb>(sp =>
            {
                holder.Inner = new MySqlDb(sp.GetRequiredService<DbOptions>());
                return holder;
            });
            s.AddSingleton<ISiteSettingsService>(sp => new HangingSettings(
                new SiteSettingsService(sp.GetRequiredService<IMySqlDb>(), sp.GetRequiredService<IDomainEventPublisher>()),
                holder
            ));
        });

        await AssertHangingDatabaseAnswersDownAtItsLimit(f, holder, clock);
    }

    [Fact]
    public async Task Hanging_database_answers_down_within_the_limit()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var f = SwitchableFactory(out var db).ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock));

        await AssertHangingDatabaseAnswersDownAtItsLimit(f, db, clock);
    }

    [Fact]
    public async Task Answers_while_the_site_requires_sign_in()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { RequireSignIn = true });

        var res = await Anonymous(f).GetAsync("/healthz");

        await AssertHealthyAnswer(res);
    }

    [Theory]
    [InlineData("/healthz/")]
    [InlineData("/HEALTHZ")]
    [InlineData("/healthz?x=1")]
    public async Task Variants_of_the_path_answer(string path)
    {
        using var f = new SiteFactory();

        var res = await Anonymous(f).GetAsync(path);

        await AssertHealthyAnswer(res);
    }

    [Fact]
    public async Task Only_get_is_allowed()
    {
        using var f = new SiteFactory();

        var res = await f.CreateClient().PostAsync("/healthz", null);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, res.StatusCode);
    }

    [Theory]
    [InlineData("/healthz")]
    [InlineData("/healthz/")]
    [InlineData("/HealthZ")]
    public void Health_requests_are_never_logged(string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = path;
        var settings = new SiteSettings { RequestLogBots = true, RequestLogStaticFiles = true };

        var entry = RequestLogMiddleware.Build(context, settings, DateTime.UtcNow, TimeSpan.FromMilliseconds(5), false);

        Assert.Null(entry);
    }
}
