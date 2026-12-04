using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Accounts;

public class AuthProviderStoreTests
{
    private const string ClientId = "client-id-1";
    private const string Secret = "super-secret-value-123";

    [Fact]
    public void Providers_ship_disabled()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<AuthProviderStore>();
        var all = store.GetAll();
        Assert.Equal(["Google", "Discord", "Facebook"], all.Select(p => p.Provider));
        Assert.All(
            all,
            p =>
            {
                Assert.False(p.Enabled);
                Assert.False(p.HasSecret);
                Assert.Null(p.ClientId);
            }
        );
        Assert.False(store.IsEnabled(AuthProviders.Google));
        Assert.Null(store.GetCredentials(AuthProviders.Google));
    }

    [Fact]
    public async Task Enable_without_credentials_refused()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<AuthProviderStore>();
        Assert.False(await store.SetEnabledAsync(AuthProviders.Discord, true));
        Assert.False(store.IsEnabled(AuthProviders.Discord));

        await store.SaveAsync(AuthProviders.Discord, ClientId, Secret);
        Assert.True(await store.SetEnabledAsync(AuthProviders.Discord, true));
        Assert.True(store.IsEnabled(AuthProviders.Discord));
    }

    [Fact]
    public async Task Secret_stored_encrypted()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<AuthProviderStore>();
        await store.SaveAsync(AuthProviders.Google, ClientId, Secret);

        var raw = await f
            .Services.GetRequiredService<IMySqlDb>()
            .ExecuteScalarAsync<string>("SELECT encrypted_secret FROM auth_providers WHERE provider = 'Google'");
        Assert.NotNull(raw);
        Assert.DoesNotContain(Secret, raw);
        Assert.Equal((ClientId, Secret), store.GetCredentials(AuthProviders.Google));
        var cfg = store.GetAll().Single(p => p.Provider == "Google");
        Assert.True(cfg.HasSecret);
        Assert.Equal(ClientId, cfg.ClientId);
    }

    [Fact]
    public async Task Save_without_secret_keeps_previous_secret()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<AuthProviderStore>();
        await store.SaveAsync(AuthProviders.Google, ClientId, Secret);
        await store.SaveAsync(AuthProviders.Google, "client-id-2", null);
        Assert.Equal(("client-id-2", Secret), store.GetCredentials(AuthProviders.Google));
    }

    [Fact]
    public async Task Count_users_only_reachable_through_provider()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<AuthProviderStore>();
        var accounts = f.Services.GetRequiredService<AccountService>();
        await accounts.SignInExternalAsync(new ExternalIdentity("Google", "g-only", "Only", null, false, null));
        var both = await accounts.SignInExternalAsync(new ExternalIdentity("Google", "g-both", "Both", null, false, null));
        var user = ((SignInOutcome.Created)both).User;
        await accounts.LinkAsync(user.Id, new ExternalIdentity("Discord", "d-both", "Both", null, false, null));

        Assert.Equal(1, await store.CountUsersOnlyReachableThroughAsync(AuthProviders.Google));
        Assert.Equal(0, await store.CountUsersOnlyReachableThroughAsync(AuthProviders.Discord));
    }

    [Fact]
    public async Task Saving_credentials_takes_effect_without_restart()
    {
        using var f = new SiteFactory();
        var monitor = f.Services.GetRequiredService<IOptionsMonitor<GoogleOptions>>();
        Assert.Equal("not-configured", monitor.Get("Google").ClientId);

        await f.Services.GetRequiredService<AuthProviderStore>().SaveAsync(AuthProviders.Google, "new-client", Secret);

        var o = monitor.Get("Google");
        Assert.Equal("new-client", o.ClientId);
        Assert.Equal(Secret, o.ClientSecret);
        Assert.Equal("External", o.SignInScheme);
    }

    [Fact]
    public async Task Import_from_configuration_creates_disabled_rows_once()
    {
        using var f = new SiteFactory()
            .WithConfig("Authentication:Google:ClientId", "cfg-id")
            .WithConfig("Authentication:Google:ClientSecret", "cfg-secret");
        var store = f.Services.GetRequiredService<AuthProviderStore>();
        Assert.Equal(("cfg-id", "cfg-secret"), store.GetCredentials(AuthProviders.Google));
        Assert.False(store.IsEnabled(AuthProviders.Google));

        await store.SaveAsync(AuthProviders.Google, "edited", null);
        await store.ImportFromConfigurationAsync();
        Assert.Equal("edited", store.GetCredentials(AuthProviders.Google)!.Value.ClientId);
    }
}
