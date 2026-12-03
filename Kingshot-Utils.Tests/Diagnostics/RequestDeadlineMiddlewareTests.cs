using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Diagnostics;

/// <summary>The middleware on its own (no site, no database): which kind a request gets and what each outcome looks like.</summary>
public class RequestDeadlineMiddlewareTests
{
    private sealed class FixedSettings(SiteSettings settings) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(settings);

        public Task SaveAsync(SiteSettings s, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static DefaultHttpContext NewContext(string path, DeadlineKind? kind = null, bool withEndpoint = true)
    {
        var services = new ServiceCollection().AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        if (withEndpoint)
        {
            var metadata = kind is { } k ? new EndpointMetadataCollection(new RequestDeadlineAttribute(k)) : EndpointMetadataCollection.Empty;
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, metadata, "probe"));
        }

        return context;
    }

    private static RequestDeadlineMiddleware Build(RequestDelegate next, FakeTimeProvider clock, SiteSettings? settings = null) =>
        new(next, new SafeSiteSettings(new FixedSettings(settings ?? new SiteSettings()), NullLogger<SafeSiteSettings>.Instance), clock);

    private static async Task<(Task Run, TaskCompletionSource Entered)> StartHangingAsync(
        HttpContext context,
        FakeTimeProvider clock,
        SiteSettings? settings = null
    )
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var middleware = Build(
            async ctx =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ctx.RequestAborted);
            },
            clock,
            settings
        );
        var run = middleware.InvokeAsync(context);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return (run, entered);
    }

    [Theory]
    [InlineData("/players", null, 10)]
    [InlineData("/admin/settings", null, 30)]
    [InlineData("/admin", null, 30)]
    [InlineData("/administrator", null, 10)]
    [InlineData("/admin/backup", DeadlineKind.Long, 120)]
    [InlineData("/players", DeadlineKind.Admin, 30)]
    public async Task Each_request_gets_the_deadline_of_its_kind(string path, DeadlineKind? kind, int seconds)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var context = NewContext(path, kind);
        var (run, _) = await StartHangingAsync(context, clock);

        clock.Advance(TimeSpan.FromSeconds(seconds - 1));
        Assert.False(run.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
    }

    [Fact]
    public async Task A_fetch_call_gets_the_json_body_and_the_retry_headers()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var context = NewContext("/players");
        var (run, _) = await StartHangingAsync(context, clock);

        clock.Advance(TimeSpan.FromSeconds(10));
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("5", context.Response.Headers.RetryAfter.ToString());
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        context.Response.Body.Position = 0;
        Assert.Equal("""{"error":"timeout"}""", await new StreamReader(context.Response.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task A_page_gets_an_empty_503_for_the_status_page_to_fill()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var context = NewContext("/players");
        context.Request.Headers.Accept = "text/html,application/xhtml+xml";
        var (run, _) = await StartHangingAsync(context, clock);

        clock.Advance(TimeSpan.FromSeconds(10));
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.Equal(0, context.Response.Body.Length);
        Assert.Null(context.Response.ContentType);
    }

    [Fact]
    public async Task The_setting_decides_the_deadline()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var context = NewContext("/players");
        var (run, _) = await StartHangingAsync(context, clock, new SiteSettings { RequestDeadlinePublicSeconds = 3 });

        clock.Advance(TimeSpan.FromSeconds(3));
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
    }

    [Fact]
    public async Task Work_that_ignores_cancellation_finishes_with_its_own_response()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var context = NewContext("/players");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = Build(
                async ctx =>
                {
                    entered.TrySetResult();
                    await release.Task; // never looks at the token
                    ctx.Response.StatusCode = StatusCodes.Status200OK;
                    await ctx.Response.WriteAsync("done");
                },
                clock
            )
            .InvokeAsync(context);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        clock.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(100); // a real pause: the middleware must not answer while the work is still running
        Assert.False(run.IsCompleted);
        release.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(10)); // no exception

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        Assert.Equal("done", await new StreamReader(context.Response.Body).ReadToEndAsync());
    }

    [Fact]
    public async Task The_original_token_comes_back_after_the_request()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var context = NewContext("/players");
        var original = context.RequestAborted;
        CancellationToken during = default;

        await Build(
                ctx =>
                {
                    during = ctx.RequestAborted;
                    return Task.CompletedTask;
                },
                clock
            )
            .InvokeAsync(context);

        Assert.NotEqual(original, during);
        Assert.Equal(original, context.RequestAborted);
    }

    [Fact]
    public async Task A_started_response_is_aborted_and_nothing_more_is_written()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var context = NewContext("/players");
        var aborted = false;
        var feature = new AbortableConnection(() => aborted = true);
        context.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(feature);
        context.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpRequestLifetimeFeature>(feature);
        feature.Started = true;
        var (run, _) = await StartHangingAsync(context, clock);

        clock.Advance(TimeSpan.FromSeconds(10));
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(aborted);
        Assert.Equal(0, context.Response.Body.Length);
    }

    [Fact]
    public async Task A_visitor_who_went_away_is_not_a_deadline()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var gone = new CancellationTokenSource();
        var context = NewContext("/players");
        context.RequestAborted = gone.Token;
        var (run, _) = await StartHangingAsync(context, clock);

        await gone.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.NotEqual(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, DeadlineKind.None)]
    public async Task No_endpoint_or_kind_none_passes_straight_through(bool noEndpoint, DeadlineKind? kind)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var context = NewContext("/players", kind, withEndpoint: !noEndpoint);
        var original = context.RequestAborted;
        CancellationToken during = default;

        await Build(
                ctx =>
                {
                    during = ctx.RequestAborted;
                    return Task.CompletedTask;
                },
                clock
            )
            .InvokeAsync(context);

        Assert.Equal(original, during);
    }
}

/// <summary>A response that reports whether it has started and records <c>Abort()</c>, to stand in for a live connection.</summary>
internal sealed class AbortableConnection(Action onAbort)
    : Microsoft.AspNetCore.Http.Features.IHttpResponseFeature,
        Microsoft.AspNetCore.Http.Features.IHttpRequestLifetimeFeature
{
    public bool Started { get; set; }
    public int StatusCode { get; set; } = 200;
    public string? ReasonPhrase { get; set; }
    public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
    public Stream Body { get; set; } = new MemoryStream();
    public bool HasStarted => Started;

    public void OnStarting(Func<object, Task> callback, object state) { }

    public void OnCompleted(Func<object, Task> callback, object state) { }

    public CancellationToken RequestAborted { get; set; }

    public void Abort() => onAbort();
}
