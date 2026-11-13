using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Keys;

public class ApiKeyStoreTests
{
    private const string Secret = "kss_abcdef1234567890WXYZ";

    private static SiteFactory EmptyConfigFactory() => new SiteFactory().WithConfig("MightPulse:ApiKey", "");

    private static IConfiguration ConfigWith(string? key) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["MightPulse:ApiKey"] = key }).Build();

    [Fact]
    public async Task Add_stores_ciphertext_not_plaintext()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var id = await store.AddAsync("main", Secret);

        var raw = await f.Services.GetRequiredService<IMySqlDb>()
            .ExecuteScalarAsync<string>("SELECT encrypted_key FROM api_keys WHERE id = @id", new { id });
        Assert.NotNull(raw);
        Assert.DoesNotContain(Secret, raw);
        Assert.DoesNotContain("abcdef1234567890", raw);
        var rec = Assert.Single(await store.ListAsync());
        Assert.Equal("WXYZ", rec.Last4);
        Assert.Equal("main", rec.Label);
        Assert.True(rec.Enabled);
        Assert.False(rec.Invalid);
    }

    [Fact]
    public async Task ListUsable_decrypts()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        await store.AddAsync("main", Secret);
        var usable = Assert.Single(await store.ListUsableAsync());
        Assert.Equal(Secret, usable.Secret);
    }

    [Fact]
    public async Task MarkInvalid_disables_and_excludes_from_usable()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var id = await store.AddAsync("main", Secret);
        var changed = 0;
        store.Changed += () => changed++;
        await store.MarkInvalidAsync(id);

        Assert.Empty(await store.ListUsableAsync());
        var rec = Assert.Single(await store.ListAsync());
        Assert.True(rec.Invalid);
        Assert.False(rec.Enabled);
        Assert.True(changed > 0);
    }

    [Fact]
    public async Task Undecryptable_rows_are_skipped_and_flagged_invalid()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var id = await store.AddAsync("main", Secret);
        await f.Services.GetRequiredService<IMySqlDb>()
            .ExecuteAsync("UPDATE api_keys SET encrypted_key = 'garbage' WHERE id = @id", new { id });

        Assert.Empty(await store.ListUsableAsync());
        Assert.True(Assert.Single(await store.ListAsync()).Invalid);
    }

    [Fact]
    public async Task Importer_imports_once_when_empty()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var importer = new ApiKeyImporter(store, ConfigWith(Secret));

        Assert.True(await importer.ImportIfEmptyAsync());
        Assert.False(await importer.ImportIfEmptyAsync());
        var rec = Assert.Single(await store.ListAsync());
        Assert.Equal("Imported from configuration", rec.Label);
        Assert.Equal(Secret, Assert.Single(await store.ListUsableAsync()).Secret);
    }

    [Fact]
    public async Task Importer_skips_when_config_empty()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var importer = new ApiKeyImporter(store, ConfigWith(" "));

        Assert.False(await importer.ImportIfEmptyAsync());
        Assert.Empty(await store.ListAsync());
    }

    [Fact]
    public async Task Startup_imports_configured_key()
    {
        using var f = new SiteFactory(); // default config has MightPulse:ApiKey = test-key
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        Assert.Single(await store.ListAsync());
    }
}
