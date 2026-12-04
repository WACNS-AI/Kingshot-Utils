using Kingshot_Utils.Paging;
using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Diagnostics;

/// <summary>
/// Pages added after the app's own pipeline: <c>/__test/boom</c> throws, <c>/__test/500</c> answers a bodiless 500.
/// Both run inside the error recorder, the exception handler and the status pages, like any controller action.
/// </summary>
internal sealed class FailingPagesStartupFilter(string message) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            next(app);
            app.Use(
                async (context, nxt) =>
                {
                    if (context.Request.Path == "/__test/boom")
                        throw new InvalidOperationException(message);
                    if (context.Request.Path == "/__test/500")
                    {
                        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                        return;
                    }

                    await nxt(context);
                }
            );
        };
}

/// <summary>An <see cref="IMySqlDb"/> whose every call fails, to prove error logging never changes the response.</summary>
internal sealed class FailingDb : IMySqlDb
{
    private static InvalidOperationException Down() => new("database is down");

    public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => throw Down();

    public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => throw Down();

    public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
        throw Down();

    public Task<T?> QuerySingleOrDefaultAsync<T>(
        string sql,
        object? param = null,
        bool readOnly = false,
        CancellationToken ct = default
    ) => throw Down();

    public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) => throw Down();

    public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw Down();
}

public class ErrorLogTests
{
    private const string StrongPassword = "a-long-enough-owner-password-for-tests";
    private static readonly Regex Reference = new("<code[^>]* dir=\"ltr\"[^>]*>([0-9a-f]{32})</code>");

    private static SiteFactory Factory(string message = "kaboom", string? environment = null)
    {
        var f = new SiteFactory()
            .WithConfig("Admin:InitialPassword", StrongPassword)
            .ConfigureTestServices(s => s.AddSingleton<IStartupFilter>(new FailingPagesStartupFilter(message)));
        return environment is null ? f : f.WithEnvironment(environment);
    }

    private static async Task<IReadOnlyList<ErrorEntry>> RowsAsync(SiteFactory f) =>
        (await f.Services.GetRequiredService<ErrorLog>().SearchAsync(null, null, KeysetRequest.FirstPage(50), CancellationToken.None)).Rows;

    [Fact]
    public async Task Unhandled_error_is_recorded_and_the_page_shows_its_reference()
    {
        using var f = Factory(environment: "Production");

        var res = await f.CreateClient().GetAsync("/__test/boom");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        var reference = Reference.Match(html).Groups[1].Value;
        Assert.Matches("^[0-9a-f]{32}$", reference);
        var row = Assert.Single(await RowsAsync(f));
        Assert.Equal(reference, row.TraceId);
        Assert.Equal("System.InvalidOperationException", row.ExceptionType);
        Assert.Equal("/__test/boom", row.Path);
        Assert.Equal("request", row.Source);
        Assert.Contains("kaboom", row.Message);
        Assert.Contains("FailingPagesStartupFilter", row.Detail); // the stack trace
    }

    [Fact]
    public async Task Errors_are_recorded_in_development_too()
    {
        using var f = Factory();

        var res = await f.CreateClient().GetAsync("/__test/boom");

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Single(await RowsAsync(f));
    }

    [Fact]
    public async Task Status_page_shows_the_failed_requests_trace_id()
    {
        using var f = Factory(environment: "Production");

        var res = await f.CreateClient().GetAsync("/__test/500");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Matches("^[0-9a-f]{32}$", Reference.Match(html).Groups[1].Value);
        Assert.Empty(await RowsAsync(f)); // no exception, nothing to record
    }

    [Fact]
    public async Task Recorded_errors_redact_keys_in_urls()
    {
        using var f = Factory("GET https://api.mightpulse.com/v1/players/1?key=abc123&kid=1 failed: Bearer sk-secret-token");

        await f.CreateClient().GetAsync("/__test/boom?token=t0k3n&page=2");

        var row = Assert.Single(await RowsAsync(f));
        Assert.Contains("key=***", row.Message);
        Assert.DoesNotContain("abc123", row.Message + row.Detail);
        Assert.DoesNotContain("sk-secret-token", row.Message + row.Detail);
        Assert.Contains("kid=1", row.Message);
        Assert.Equal("?token=***&page=2", row.Query);
    }

    [Fact]
    public async Task Error_log_keeps_no_query_string_when_the_owner_turned_them_off()
    {
        using var f = Factory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { RequestLogQueryStrings = false });

        await f.CreateClient().GetAsync("/__test/boom?page=2&player=183828662");

        var row = Assert.Single(await RowsAsync(f));
        Assert.Null(row.Query);
        Assert.Equal("/__test/boom", row.Path);
    }

    [Fact]
    public async Task Error_log_write_failure_does_not_change_the_response()
    {
        using var f = Factory(environment: "Production")
            .ConfigureTestServices(s =>
                s.AddSingleton(sp => new ErrorLog(
                    new FailingDb(),
                    sp.GetRequiredService<ISiteSettingsService>(),
                    TimeProvider.System
                ))
            );

        var res = await f.CreateClient().GetAsync("/__test/boom");

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Matches(Reference, await res.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("https://x/y?key=abc&kid=1", "https://x/y?key=***&kid=1")]
    [InlineData("api_key=abc password=hunter2", "api_key=*** password=***")]
    [InlineData("Authorization: Bearer abc.def-ghi", "Authorization: Bearer ***")]
    [InlineData("nothing secret here", "nothing secret here")]
    public void Redact_hides_secret_values(string input, string expected) => Assert.Equal(expected, Redact.Text(input));
}
