using System.Diagnostics;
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
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Diagnostics;

/// <summary>
/// Passes everything to the real database until a test flips <see cref="Mode"/>, so the site starts normally and only the
/// health query then fails or hangs.
/// </summary>
internal sealed class SwitchableDb : IMySqlDb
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

    // Fail and Hang apply to every call, as a real outage would.
    private async Task Gate(CancellationToken ct)
    {
        if (Mode == DbMode.Fail)
            throw new InvalidOperationException("database is down");
        if (Mode == DbMode.Hang)
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
    }

    public async Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default)
    {
        await Gate(ct);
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
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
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

    [Fact]
    public async Task Hanging_database_and_settings_still_answer_down_within_the_limit()
    {
        var holder = new SwitchableDb();
        using var f = new SiteFactory().ConfigureTestServices(s =>
        {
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
        var client = Anonymous(f);
        await client.GetAsync("/healthz"); // boots the host while the database still answers
        holder.Mode = SwitchableDb.DbMode.Hang;

        var watch = Stopwatch.StartNew();
        var res = await client.GetAsync("/healthz");
        watch.Stop();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(6), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task Hanging_database_answers_down_within_the_limit()
    {
        using var f = SwitchableFactory(out var db);
        var client = f.CreateClient();
        db.Mode = SwitchableDb.DbMode.Hang;

        var watch = Stopwatch.StartNew();
        var res = await client.GetAsync("/healthz");
        watch.Stop();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(6), $"took {watch.Elapsed}");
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
