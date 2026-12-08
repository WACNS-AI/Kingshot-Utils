using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Diagnostics;

public class TracingTests
{
    private static readonly Regex Reference = new("<code[^>]* dir=\"ltr\"[^>]*>([0-9a-f]{32})</code>");

    [Fact]
    public async Task Request_log_rows_carry_the_trace_id()
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IStartupFilter>(new FailingPagesStartupFilter("x")));

        var html = await (await f.CreateClient().GetAsync("/__test/500")).Content.ReadAsStringAsync();
        var reference = Reference.Match(html).Groups[1].Value;
        await f.Services.GetRequiredService<RequestLogWriter>().FlushAsync();

        var stored = await f.Services.GetRequiredService<IMySqlDb>()
            .ExecuteScalarAsync<string>("SELECT trace_id FROM request_log WHERE path = '/__test/500' ORDER BY id DESC LIMIT 1");
        Assert.Matches("^[0-9a-f]{32}$", reference);
        Assert.Equal(reference, stored);
    }

    [Fact]
    public async Task Audit_rows_carry_the_trace_id_of_the_admin_request()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);

        await admin.PostFormAsync("/admin/controls", "/admin/cached-only", new() { ["enabled"] = "true" });
        await f.Services.GetRequiredService<RequestLogWriter>().FlushAsync();

        var db = f.Services.GetRequiredService<IMySqlDb>();
        var auditTrace = await db.ExecuteScalarAsync<string>(
            "SELECT trace_id FROM audit_log WHERE action LIKE 'admin.%' ORDER BY id DESC LIMIT 1"
        );
        Assert.Matches("^[0-9a-f]{32}$", auditTrace!);
        Assert.Equal(
            1,
            await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM request_log WHERE trace_id = @t AND method = 'POST'",
                new { t = auditTrace }
            )
        );
    }

    [Fact]
    public async Task MightPulse_calls_create_spans_without_the_api_key()
    {
        var seen = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == Telemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            // The listener is process-wide: other test hosts running beside this test stop spans too (a SnapshotJob tick was
            // seen here once). Keep only the spans stopped in this test's own async flow.
            ActivityStopped = a =>
            {
                if (!OwnCalls.Value)
                    return;
                lock (seen)
                    seen.Add(a);
            },
        };
        ActivitySource.AddActivityListener(listener);
        var handler = new FakeHttpHandler();
        handler.Enqueue(HttpStatusCode.OK, TestFixtures.Read("player_full.json"));
        var client = new MightPulseHttpClient(new HttpClient(handler), Options.Create(new MightPulseOptions()), "secret-test-key");

        OwnCalls.Value = true;
        await client.GetPlayerAsync("183828662");
        OwnCalls.Value = false;

        Activity span;
        lock (seen)
            span = Assert.Single(seen);
        Assert.Equal("MightPulse GET", span.DisplayName);
        Assert.Equal("Ok", span.GetTagItem("mightpulse.status"));
        Assert.Contains("/players/183828662", span.GetTagItem("mightpulse.path") as string);
        Assert.DoesNotContain(span.TagObjects, t => (t.Value?.ToString() ?? "").Contains("secret-test-key"));
    }

    /// <summary>Set only in the MightPulse span test's own async flow, so spans from other test hosts running in parallel are ignored.</summary>
    private static readonly AsyncLocal<bool> OwnCalls = new();

    /// <summary>Set only in this test's own async flow, so ticks from other test hosts running in parallel are ignored.</summary>
    private static readonly AsyncLocal<bool> OwnTicks = new();

    [Fact]
    public async Task Background_ticks_get_their_own_trace_id()
    {
        var seen = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == Telemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a =>
            {
                // The listener is process-wide: other hosts' timers stop ticks too. Keep only the ones run below.
                if (!OwnTicks.Value || a.DisplayName != "HomeRefreshJob tick")
                    return;
                lock (seen)
                    seen.Add(a);
            },
        };
        ActivitySource.AddActivityListener(listener);
        using var f = new SiteFactory();
        var job = f.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<HomeRefreshJob>().Single();

        OwnTicks.Value = true;
        await job.RunOnceAsync(DateTimeOffset.UtcNow, CancellationToken.None);
        await job.RunOnceAsync(DateTimeOffset.UtcNow, CancellationToken.None);
        OwnTicks.Value = false;

        List<Activity> ticks;
        lock (seen)
            ticks = seen.ToList();
        Assert.Equal(2, ticks.Count);
        Assert.NotEqual(ticks[0].TraceId, ticks[1].TraceId);
        Assert.Equal(default, ticks[0].ParentSpanId);
    }
}
