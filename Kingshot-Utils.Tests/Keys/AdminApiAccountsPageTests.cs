using System.Net;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Keys;

public class AdminApiAccountsPageTests
{
    [Fact]
    public async Task Accounts_page_requires_owner()
    {
        using var f = new SiteFactory();
        var response = await f.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/admin/api-accounts");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task Owner_creates_renames_and_deletes_an_empty_account()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var store = f.Services.GetRequiredService<ApiKeyAccountStore>();

        var added = await owner.PostFormAsync("/admin/api-accounts", "/admin/api-accounts/add", new() { ["name"] = "Second Discord" });
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        var account = Assert.Single((await store.ListAsync()).Where(a => a.Name == "Second Discord"));
        Assert.Contains("data-account-id=\"" + account.Id + "\"", await (await owner.GetAsync("/admin/api-accounts")).Content.ReadAsStringAsync());

        var renamed = await owner.PostFormAsync("/admin/api-accounts", $"/admin/api-accounts/{account.Id}/rename",
            new() { ["name"] = "Other Discord" });
        Assert.Equal(HttpStatusCode.Redirect, renamed.StatusCode);
        Assert.Equal("Other Discord", Assert.Single((await store.ListAsync()).Where(a => a.Id == account.Id)).Name);
        Assert.Equal(account.GroupKey, Assert.Single((await store.ListAsync()).Where(a => a.Id == account.Id)).GroupKey);

        var deleted = await owner.PostFormAsync("/admin/api-accounts", $"/admin/api-accounts/{account.Id}/delete", new());
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.DoesNotContain(await store.ListAsync(), a => a.Id == account.Id);
    }

    [Fact]
    public async Task Account_with_keys_cannot_be_deleted()
    {
        using var f = new SiteFactory().WithConfig("MightPulse:ApiKey", "");
        var owner = await AdminSession.SignedInAsync(f);
        var accounts = f.Services.GetRequiredService<ApiKeyAccountStore>();
        var accountId = await accounts.CreateAsync("Used account");
        var groupKey = await accounts.GroupKeyAsync(accountId);
        await f.Services.GetRequiredService<ApiKeyStore>().AddAsync("test", "kss_accountkey12345678", accountGroup: groupKey!);

        var response = await owner.PostFormAsync("/admin/api-accounts", $"/admin/api-accounts/{accountId}/delete", new());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-admin-error=\"InUse\"", await response.Content.ReadAsStringAsync());
        Assert.Contains(await accounts.ListAsync(), a => a.Id == accountId);
    }

    [Fact]
    public async Task Renaming_an_account_keeps_its_quota_identity()
    {
        using var f = new SiteFactory().WithConfig("MightPulse:ApiKey", "");
        var owner = await AdminSession.SignedInAsync(f);
        var accounts = f.Services.GetRequiredService<ApiKeyAccountStore>();
        var accountId = await accounts.CreateAsync("Old name");
        var groupKey = await accounts.GroupKeyAsync(accountId);
        await f.Services.GetRequiredService<ApiKeyStore>().AddAsync("test", "kss_accountkey12345678", accountGroup: groupKey!);
        var pool = f.Services.GetRequiredService<ApiKeyPool>();
        await pool.ReloadAsync();
        var governor = Assert.Single(pool.UsageLeases()).Governor;

        await owner.PostFormAsync("/admin/api-accounts", $"/admin/api-accounts/{accountId}/rename",
            new() { ["name"] = "New name" });

        Assert.Same(governor, Assert.Single(pool.UsageLeases()).Governor);
        Assert.Equal("New name", Assert.Single(pool.Snapshot()).AccountName);
        Assert.Equal(groupKey, Assert.Single(await f.Services.GetRequiredService<ApiKeyStore>().ListAsync()).AccountGroup);
    }
}
