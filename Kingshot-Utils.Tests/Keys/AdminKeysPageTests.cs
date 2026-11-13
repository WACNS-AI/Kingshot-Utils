using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Keys;

public class AdminKeysPageTests
{
    private const string Secret = "kss_abcdef1234567890WXYZ";

    private sealed class FakeTester(MightPulseStatus status) : IApiKeyTester
    {
        public List<string> Tested { get; } = [];

        public Task<MightPulseStatus> TestAsync(string key, CancellationToken ct = default)
        {
            Tested.Add(key);
            return Task.FromResult(status);
        }
    }

    private static SiteFactory Factory(FakeTester tester) =>
        new SiteFactory().WithConfig("MightPulse:ApiKey", "")
            .ConfigureTestServices(s => s.AddSingleton<IApiKeyTester>(tester));

    private static Dictionary<string, string> AddForm(string label = "main", string key = Secret) =>
        new() { ["label"] = label, ["key"] = key };

    [Fact]
    public async Task Keys_page_requires_owner()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Ok));
        var client = f.CreateClient(new() { AllowAutoRedirect = false });
        var res = await client.GetAsync("/admin/keys");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("/admin/login", res.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Add_key_tests_it_with_usage_before_saving()
    {
        var tester = new FakeTester(MightPulseStatus.Unauthorized);
        using var f = Factory(tester);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/keys", "/admin/keys/add", AddForm());
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"KeyRejected\"", html);
        Assert.DoesNotContain(Secret, html);
        Assert.Equal([Secret], tester.Tested);
        Assert.Empty(await f.Services.GetRequiredService<ApiKeyStore>().ListAsync());
    }

    [Fact]
    public async Task Add_key_validates_label_and_length()
    {
        var tester = new FakeTester(MightPulseStatus.Ok);
        using var f = Factory(tester);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/keys", "/admin/keys/add", AddForm(label: " ", key: "short"));
        var html = await res.Content.ReadAsStringAsync();

        Assert.Contains("data-admin-error=\"KeyLabel\"", html);
        Assert.Contains("data-admin-error=\"KeyLength\"", html);
        Assert.Empty(tester.Tested);
    }

    [Fact]
    public async Task Saved_key_is_shown_masked_only()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Ok));
        var owner = await AdminSession.SignedInAsync(f);

        var add = await owner.PostFormAsync("/admin/keys", "/admin/keys/add", AddForm(key: "  " + Secret + "  "));
        Assert.Equal(HttpStatusCode.Redirect, add.StatusCode);

        var html = await (await owner.GetAsync("/admin/keys")).Content.ReadAsStringAsync();
        Assert.Contains("••••WXYZ", html);
        Assert.DoesNotContain(Secret, html);
        Assert.DoesNotContain("abcdef1234567890", html);
    }

    [Fact]
    public async Task Keys_page_shows_each_keys_remaining_day_figure_and_breaker_state()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Ok));
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var pool = f.Services.GetRequiredService<ApiKeyPool>();
        var owner = await AdminSession.SignedInAsync(f);
        var id = await store.AddAsync("main", Secret);
        await pool.ReloadAsync();
        pool.LeaseOf(id)!.Governor.Observe(new RateLimitSnapshot(120, 100, null, 10000, 4321, null));

        var html = await (await owner.GetAsync("/admin/keys")).Content.ReadAsStringAsync();

        Assert.Matches($"data-key-id=\"{id}\"", html);
        Assert.Contains("data-remaining-day=\"4321\"", html);
        Assert.Contains("4,321", html);
        Assert.Contains("data-breaker=\"closed\"", html);
        Assert.DoesNotContain(Secret, html);
    }

    [Fact]
    public async Task Status_tab_lists_per_key_health()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Ok))
            .ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(new FakeMightPulseClient()));
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var pool = f.Services.GetRequiredService<ApiKeyPool>();
        var owner = await AdminSession.SignedInAsync(f);
        var id = await store.AddAsync("main", Secret);
        await pool.ReloadAsync();
        pool.LeaseOf(id)!.Governor.Observe(new RateLimitSnapshot(120, 100, null, 10000, 777, null));

        var html = await (await owner.GetAsync("/admin?tab=status")).Content.ReadAsStringAsync();

        Assert.Contains("data-remaining-day=\"777\"", html);
        Assert.DoesNotContain(Secret, html);
    }

    [Fact]
    public async Task Disable_and_delete_work()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Ok));
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var owner = await AdminSession.SignedInAsync(f);
        var id = await store.AddAsync("main", Secret);

        var off = await owner.PostFormAsync("/admin/keys", $"/admin/keys/{id}/enabled", new() { ["enabled"] = "false" });
        Assert.Equal(HttpStatusCode.Redirect, off.StatusCode);
        Assert.False(Assert.Single(await store.ListAsync()).Enabled);

        var on = await owner.PostFormAsync("/admin/keys", $"/admin/keys/{id}/enabled", new() { ["enabled"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, on.StatusCode);
        Assert.True(Assert.Single(await store.ListAsync()).Enabled);

        var del = await owner.PostFormAsync("/admin/keys", $"/admin/keys/{id}/delete", new());
        Assert.Equal(HttpStatusCode.Redirect, del.StatusCode);
        Assert.Empty(await store.ListAsync());
    }
}
