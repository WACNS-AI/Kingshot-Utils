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

    private sealed class FakeTester(MightPulseStatus status, bool? mighty = null) : IApiKeyTester
    {
        public List<string> Tested { get; } = [];
        public bool? Mighty { get; set; } = mighty;

        public Task<ApiKeyCheck> TestAsync(string key, CancellationToken ct = default)
        {
            Tested.Add(key);
            return Task.FromResult(new ApiKeyCheck(status, status == MightPulseStatus.Ok ? Mighty : null));
        }
    }

    private sealed class SlowTester : IApiKeyTester
    {
        public async Task<ApiKeyCheck> TestAsync(string key, CancellationToken ct = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("The automatic check should be cancelled.");
        }
    }

    private static SiteFactory Factory(FakeTester tester) =>
        new SiteFactory().WithConfig("MightPulse:ApiKey", "").ConfigureTestServices(s =>
        {
            s.AddSingleton<IApiKeyTester>(tester);
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(new FakeMightPulseClient()));
        });

    private static Dictionary<string, string> AddForm(string label = "main", string key = Secret) =>
        new() { ["label"] = label, ["key"] = key, ["accountId"] = "1" };

    [Fact]
    public async Task Key_controls_render_when_an_automatic_plan_check_stalls()
    {
        using var f = new SiteFactory().WithConfig("MightPulse:ApiKey", "")
            .ConfigureTestServices(s => s.AddSingleton<IApiKeyTester, SlowTester>());
        var owner = await AdminSession.SignedInAsync(f);
        var id = await f.Services.GetRequiredService<ApiKeyStore>().AddAsync("unchecked", Secret);

        var response = await owner.GetAsync("/admin/keys").WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"/admin/keys/{id}/delete", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Keys_page_requires_owner()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Ok));
        var client = f.CreateClient(new() { AllowAutoRedirect = false });
        var res = await client.GetAsync("/admin/keys");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("/signin", res.Headers.Location!.ToString());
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
    public async Task Failed_add_keeps_the_selected_account_for_retry()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Unavailable));
        var owner = await AdminSession.SignedInAsync(f);
        var accountId = await f.Services.GetRequiredService<ApiKeyAccountStore>().CreateAsync("second account");
        var form = AddForm();
        form["accountId"] = accountId.ToString();

        var html = await (await owner.PostFormAsync("/admin/keys", "/admin/keys/add", form)).Content.ReadAsStringAsync();

        Assert.Contains("id=\"accountId\" name=\"accountId\"", html);
        Assert.Contains($"value=\"{accountId}\" selected=\"selected\"", html);
        Assert.DoesNotContain(Secret, html);
    }

    [Fact]
    public async Task Add_key_validates_label_and_length()
    {
        var tester = new FakeTester(MightPulseStatus.Ok);
        using var f = Factory(tester);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/keys", "/admin/keys/add", AddForm(label: new string('x', 81), key: "short"));
        var html = await res.Content.ReadAsStringAsync();

        Assert.Contains("data-admin-error=\"KeyLabel\"", html);
        Assert.Contains("data-admin-error=\"KeyLength\"", html);
        Assert.Empty(tester.Tested);
    }

    [Fact]
    public async Task Blank_labels_get_stable_key_numbers()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Ok));
        var owner = await AdminSession.SignedInAsync(f);
        var store = f.Services.GetRequiredService<ApiKeyStore>();

        var first = await owner.PostFormAsync("/admin/keys", "/admin/keys/add", AddForm(label: " "));
        var second = await owner.PostFormAsync(
            "/admin/keys", "/admin/keys/add", AddForm(label: "", key: "kss_different1234567890WXYZ")
        );

        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        var keys = await store.ListAsync();
        Assert.Equal(2, keys.Count);
        Assert.All(keys, key => Assert.Equal($"Key {key.Id}", key.Label));
        Assert.NotEqual(keys[0].Label, keys[1].Label);
        var html = await (await owner.GetAsync("/admin/keys")).Content.ReadAsStringAsync();
        Assert.Contains(keys[0].Label, html);
        Assert.Contains(keys[1].Label, html);
        Assert.DoesNotContain(Secret, html);
        Assert.DoesNotContain("kss_different1234567890WXYZ", html);
    }

    [Fact]
    public async Task Owner_can_assign_existing_key_to_a_different_account()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Ok));
        var owner = await AdminSession.SignedInAsync(f);
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var accounts = f.Services.GetRequiredService<ApiKeyAccountStore>();
        var accountId = await accounts.CreateAsync("second account");
        var groupKey = await accounts.GroupKeyAsync(accountId);
        var id = await store.AddAsync("other account", Secret);

        var response = await owner.PostFormAsync("/admin/keys", $"/admin/keys/{id}/account",
            new Dictionary<string, string> { ["accountId"] = accountId.ToString() });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(groupKey, Assert.Single(await store.ListAsync()).AccountGroup);
        var pool = f.Services.GetRequiredService<ApiKeyPool>();
        await pool.ReloadAsync();
        Assert.Equal(groupKey, Assert.Single(pool.Snapshot()).AccountGroup);
    }

    [Fact]
    public async Task New_key_is_assigned_to_the_selected_account()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Ok));
        var owner = await AdminSession.SignedInAsync(f);
        var accounts = f.Services.GetRequiredService<ApiKeyAccountStore>();
        var accountId = await accounts.CreateAsync("second account");
        var form = AddForm();
        form["accountId"] = accountId.ToString();

        var response = await owner.PostFormAsync("/admin/keys", "/admin/keys/add", form);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var key = Assert.Single(await f.Services.GetRequiredService<ApiKeyStore>().ListAsync());
        Assert.Equal(accountId, key.AccountId);
        Assert.Equal("second account", key.AccountName);
    }

    [Fact]
    public async Task Adding_the_same_key_again_shows_an_error_without_saving_it()
    {
        using var f = Factory(new FakeTester(MightPulseStatus.Ok));
        var owner = await AdminSession.SignedInAsync(f);

        var first = await owner.PostFormAsync("/admin/keys", "/admin/keys/add", AddForm(label: "first"));
        var duplicate = await owner.PostFormAsync("/admin/keys", "/admin/keys/add", AddForm(label: "second"));
        var html = await duplicate.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Contains("data-admin-error=\"KeyDuplicate\"", html);
        Assert.DoesNotContain(Secret, html);
        Assert.Equal("first", Assert.Single(await f.Services.GetRequiredService<ApiKeyStore>().ListAsync()).Label);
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
    public async Task Keys_show_their_plan_from_usage_and_can_be_checked_again()
    {
        var tester = new FakeTester(MightPulseStatus.Ok, mighty: true);
        using var f = Factory(tester);
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var owner = await AdminSession.SignedInAsync(f);

        // Added: the plan comes with the test call.
        await owner.PostFormAsync("/admin/keys", "/admin/keys/add", AddForm(label: "paid"));
        var paid = (await store.ListAsync()).Single();
        Assert.True(paid.Mighty);
        Assert.Contains("data-key-tier=\"mighty\"", await (await owner.GetAsync("/admin/keys")).Content.ReadAsStringAsync());

        // A key stored before plans were recorded is checked by the background usage check.
        tester.Mighty = false;
        var old = await store.AddAsync("old", "kss_zzzzzzzzzzzzzzzz9999");
        await UsageCheckTestSupport.CheckedAsync(f);
        var html = await (await owner.GetAsync("/admin/keys")).Content.ReadAsStringAsync();
        Assert.Matches($"data-key-id=\"{old}\"[\\s\\S]*?data-key-tier=\"free\"", html);
        Assert.DoesNotContain("kss_zzzzzzzzzzzzzzzz9999", html);

        // "Check plan" asks again.
        tester.Mighty = true;
        var res = await owner.PostFormAsync("/admin/keys", $"/admin/keys/{old}/check", []);
        Assert.Equal("/admin/keys?done=checked", res.Headers.Location!.OriginalString);
        Assert.True((await store.ListAsync()).Single(k => k.Id == old).Mighty);
    }

    [Fact]
    public async Task A_mighty_required_refusal_records_the_key_as_free()
    {
        var store = new FakeApiKeyStore().Add(1);
        var pool = new ApiKeyPool(store, TimeProvider.System);
        await pool.ReloadAsync();

        pool.Report(pool.LeaseOf(1)!, MightPulseStatus.Forbidden, null, "kvk:1", "mighty_required");

        for (var i = 0; i < 100 && store.Tiers.Count == 0; i++)
            await Task.Delay(20);
        Assert.Equal([(1, (bool?)false)], store.Tiers);
        Assert.Empty(store.MarkedInvalid); // still a working key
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

        var html = await (await owner.GetAsync("/admin/status")).Content.ReadAsStringAsync();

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
