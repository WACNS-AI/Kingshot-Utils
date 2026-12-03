using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Infrastructure.UsageCheckTestSupport;

namespace Kingshot_Utils.Tests.Keys;

public class ApiKeyUsageCheckTests
{
    private const string Secret = "kss_abcdef1234567890WXYZ";

    private static UsageDto Usage(int used, int limit) =>
        new()
        {
            Daily = new UsageWindowDto { Used = used, Limit = limit },
            Minute = new UsageWindowDto { Used = 10, Limit = 100 },
        };

    private static SiteFactory SiteWith(FakeMightPulseClient fake) =>
        new SiteFactory().WithConfig("MightPulse:ApiKey", "").ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
            s.AddSingleton<IApiKeyTester>(new FixedApiKeyTester(MightPulseStatus.Ok, false));
        });

    /// <summary>
    /// Adds the key and waits until the key pool has it. The store tells the pool to reload in the background, so a check
    /// started straight after the add can read the pool before the reload lands, see no keys, and finish without a call.
    /// </summary>
    private static async Task AddKeyAsync(SiteFactory f)
    {
        await f.Services.GetRequiredService<ApiKeyStore>().AddAsync("main", Secret);
        var pool = f.Services.GetRequiredService<ApiKeyPool>();
        Assert.True(await Eventually.UntilAsync(() => pool.UsageLeases().Count == 1));
    }

    private static FakeMightPulseClient NeverAnswers() => new() { UsageGate = new TaskCompletionSource().Task };

    [Fact]
    public async Task Opening_the_keys_page_makes_no_usage_call_in_the_request()
    {
        using var f = SiteWith(NeverAnswers());
        await AddKeyAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var response = await owner.GetAsync("/admin/keys").WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-usage-never", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Opening_the_usage_page_makes_no_usage_call_in_the_request()
    {
        using var f = SiteWith(NeverAnswers());
        await AddKeyAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var response = await owner.GetAsync("/admin/usage").WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-usage-never", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Status_tab_makes_no_usage_call_in_the_request()
    {
        using var f = SiteWith(NeverAnswers());
        await AddKeyAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var response = await owner.GetAsync("/admin/status").WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-usage-never", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Check_now_fills_the_last_result()
    {
        var fake = new FakeMightPulseClient();
        fake.Usage.Returns(Usage(1_000, 10_000));
        using var f = SiteWith(fake);
        await AddKeyAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var post = await owner.PostFormAsync("/admin/usage", "/admin/usage/check", []);
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.Equal("/admin/usage?done=checking", post.Headers.Location!.OriginalString);
        await WaitIdleAsync(f.Services.GetRequiredService<ApiKeyUsageService>());

        var html = await (await owner.GetAsync("/admin/usage")).Content.ReadAsStringAsync();
        Assert.Contains("1,000 <small>/ 10,000", html);
        Assert.Contains("data-usage-checked", html);
    }

    [Fact]
    public async Task A_second_check_while_one_runs_does_not_start_another()
    {
        var fake = NeverAnswers();
        using var f = SiteWith(fake);
        await AddKeyAsync(f);
        var usage = f.Services.GetRequiredService<ApiKeyUsageService>();

        Assert.True(usage.StartCheck());
        Assert.False(usage.StartCheck());

        Assert.True(await Eventually.UntilAsync(() => fake.Usage.Calls >= 1));
        await Task.Delay(100);
        Assert.Equal(1, fake.Usage.Calls);
        Assert.True(usage.Checking);
    }

    [Fact]
    public async Task A_failed_check_keeps_the_previous_result()
    {
        var fake = new FakeMightPulseClient();
        fake.Usage.Returns(Usage(1_000, 10_000));
        using var f = SiteWith(fake);
        await AddKeyAsync(f);
        var owner = await AdminSession.SignedInAsync(f);
        var usage = f.Services.GetRequiredService<ApiKeyUsageService>();
        await CheckedAsync(f);
        var first = usage.Last;
        Assert.NotNull(first);

        fake.Usage.Throws = new InvalidOperationException("provider exploded");
        await CheckedAsync(f);

        Assert.Same(first, usage.Last);
        Assert.NotNull(usage.FailedUtc);
        var html = await (await owner.GetAsync("/admin/usage")).Content.ReadAsStringAsync();
        Assert.Contains("1,000 <small>/ 10,000", html);
        Assert.Contains("data-usage-failed", html);
    }

    [Fact]
    public async Task A_check_that_outlives_its_time_limit_ends_as_failed()
    {
        using var f = SiteWith(NeverAnswers());
        await AddKeyAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { UsageCheckSeconds = SiteSettings.MinUsageCheckSeconds });
        var usage = f.Services.GetRequiredService<ApiKeyUsageService>();
        var owner = await AdminSession.SignedInAsync(f);

        usage.StartCheck();
        await WaitIdleAsync(usage, TimeSpan.FromSeconds(20));

        Assert.Null(usage.Last);
        Assert.NotNull(usage.FailedUtc);
        var html = await (await owner.GetAsync("/admin/usage")).Content.ReadAsStringAsync();
        Assert.Contains("data-usage-failed", html);
        Assert.DoesNotContain("data-usage-checking", html);
    }

    [Fact]
    public async Task A_check_that_no_key_answers_is_shown_as_failed_not_as_empty_success()
    {
        var fake = new FakeMightPulseClient(); // every usage call answers NotFound
        using var f = SiteWith(fake);
        await AddKeyAsync(f);
        var owner = await AdminSession.SignedInAsync(f);
        var usage = f.Services.GetRequiredService<ApiKeyUsageService>();

        await CheckedAsync(f);

        Assert.Null(usage.Last);
        Assert.NotNull(usage.FailedUtc);
        var html = await (await owner.GetAsync("/admin/keys")).Content.ReadAsStringAsync();
        Assert.Contains("data-usage-failed", html);
    }
}
