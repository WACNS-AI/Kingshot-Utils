using System.Net;
using System.Net.Http.Headers;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Diagnostics;

/// <summary>Lets a test wait until the probe action is running, so the request's deadline timer exists before the clock moves.</summary>
public sealed class DeadlineProbeGate
{
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Enter() => _entered.TrySetResult();

    public Task EnteredAsync() => _entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
}

/// <summary>Test-only actions that never finish on their own, under a visitor path and an admin path.</summary>
[AllowAnonymous]
public sealed class DeadlineProbeController : Controller
{
    [HttpGet("/__test/slow")]
    public Task<IActionResult> Slow([FromServices] DeadlineProbeGate gate) => WaitAsync(gate);

    [HttpGet("/admin/__test/slow")]
    public Task<IActionResult> AdminSlow([FromServices] DeadlineProbeGate gate) => WaitAsync(gate);

    [HttpGet("/__test/slow-started")]
    public async Task SlowStarted([FromServices] DeadlineProbeGate gate)
    {
        await Response.Body.WriteAsync(new byte[] { (byte)'x' }, HttpContext.RequestAborted);
        await Response.Body.FlushAsync(HttpContext.RequestAborted);
        gate.Enter();
        await Task.Delay(Timeout.Infinite, HttpContext.RequestAborted);
    }

    private async Task<IActionResult> WaitAsync(DeadlineProbeGate gate)
    {
        gate.Enter();
        await Task.Delay(Timeout.Infinite, HttpContext.RequestAborted);
        return Ok();
    }
}

public class RequestDeadlineTests
{
    private sealed record Site(SiteFactory Factory, FakeTimeProvider Clock, DeadlineProbeGate Gate) : IDisposable
    {
        public void Dispose() => Factory.Dispose();
    }

    private static Site NewSite()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var gate = new DeadlineProbeGate();
        var factory = new SiteFactory().WithRealDeadlines().ConfigureTestServices(s =>
        {
            s.AddSingleton<TimeProvider>(clock);
            s.AddSingleton(gate);
            s.AddControllersWithViews().AddApplicationPart(typeof(DeadlineProbeController).Assembly);
        });
        return new Site(factory, clock, gate);
    }

    private static async Task<HttpResponseMessage> RunPastAsync(Site site, string path, int seconds, string? accept = null)
    {
        var client = site.Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accept is not null)
            request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse(accept));
        var pending = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        await site.Gate.EnteredAsync();
        site.Clock.Advance(TimeSpan.FromSeconds(seconds));
        return await pending.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Public_page_past_its_deadline_gets_the_branded_503()
    {
        using var site = NewSite();

        var res = await RunPastAsync(site, "/__test/slow", 10, "text/html");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Equal("5", Assert.Single(res.Headers.GetValues("Retry-After")));
        Assert.Contains("data-status-page=\"503\"", html);
        Assert.Contains("This is taking too long", html);
    }

    [Fact]
    public async Task Fetch_call_past_its_deadline_gets_json()
    {
        using var site = NewSite();

        var res = await RunPastAsync(site, "/__test/slow", 10, "application/json");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Equal("""{"error":"timeout"}""", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Admin_page_uses_the_admin_deadline()
    {
        using var site = NewSite();
        var client = site.Factory.CreateClient();

        var pending = client.GetAsync("/admin/__test/slow");
        await site.Gate.EnteredAsync();
        site.Clock.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(200); // a real pause: the deadline has not fired, so nothing should have changed
        Assert.False(pending.IsCompleted);

        site.Clock.Advance(TimeSpan.FromSeconds(20));
        var res = await pending.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
    }

    [Fact]
    public async Task A_started_response_is_cut_without_a_second_response()
    {
        using var site = NewSite();
        var errors = site.Factory.Services.GetRequiredService<IMySqlDb>();
        var before = await errors.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM error_log");
        var client = site.Factory.CreateClient();

        using var res = await client.GetAsync("/__test/slow-started", HttpCompletionOption.ResponseHeadersRead);
        await site.Gate.EnteredAsync();
        site.Clock.Advance(TimeSpan.FromSeconds(10));

        // The connection is cut: reading the rest of the body ends early or fails, but never yields a 503 page.
        try
        {
            await using var body = await res.Content.ReadAsStreamAsync();
            var buffer = new byte[1024];
            var total = 0;
            int read;
            while ((read = await body.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(30))) > 0)
                total += read;
            Assert.Equal(1, total);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            // also a valid way for a cut connection to look from the client
        }

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(before, await errors.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM error_log"));
    }

    [Fact]
    public async Task Changing_the_setting_changes_the_deadline()
    {
        using var site = NewSite();
        await site.Factory.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { RequestDeadlinePublicSeconds = 3 });
        site.Clock.Advance(SiteSettingsService.CacheLifetime + TimeSpan.FromSeconds(1));

        var res = await RunPastAsync(site, "/__test/slow", 3, "application/json");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
    }

    [Fact]
    public async Task Healthz_has_no_deadline_middleware()
    {
        using var site = NewSite();

        var res = await site.Factory.CreateClient().GetAsync("/healthz");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }
}
