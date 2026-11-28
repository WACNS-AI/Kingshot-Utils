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
    public async Task Add_works_with_a_single_connection_available()
    {
        using var f = EmptyConfigFactory();
        var connection = new MySqlConnector.MySqlConnectionStringBuilder(f.DefaultConnectionString) { MaximumPoolSize = 1 };
        var services = f.Services;
        var db = new MySqlDb(new DbOptions { ConnectionString = connection.ConnectionString });
        var store = new ApiKeyStore(db,
            services.GetRequiredService<Kingshot_Utils.Secrets.ISecretProtector>(),
            services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ApiKeyStore>>());
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await store.AddAsync("single connection", Secret, deadline.Token);

        Assert.Single(await store.ListAsync());
    }

    [Fact]
    public async Task Concurrent_startup_imports_of_the_same_key_complete_successfully()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var importer = new ApiKeyImporter(store, ConfigWith(Secret), db);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => importer.ImportIfEmptyAsync()));

        Assert.Single(results, imported => imported);
        Assert.Single(await store.ListAsync());
        Assert.False(await importer.ImportIfEmptyAsync());
    }

    [Fact]
    public async Task Add_stores_ciphertext_not_plaintext()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var id = await store.AddAsync("main", Secret);

        var raw = await f
            .Services.GetRequiredService<IMySqlDb>()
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
    public async Task Duplicate_secret_is_rejected_even_when_disabled_but_another_key_with_the_same_last_four_is_allowed()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var id = await store.AddAsync("first", Secret);
        await store.SetEnabledAsync(id, false);

        await Assert.ThrowsAsync<DuplicateApiKeyException>(() => store.AddAsync("second", Secret));
        await store.AddAsync("different", "kss_different1234567890WXYZ");

        Assert.Equal(2, (await store.ListAsync()).Count);
    }

    [Fact]
    public async Task Concurrent_adds_of_the_same_secret_save_only_one_key()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();

        async Task<Exception?> AttemptAsync()
        {
            try
            {
                await store.AddAsync("same", Secret);
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }

        var results = await Task.WhenAll(AttemptAsync(), AttemptAsync());
        Assert.Single(results, result => result is null);
        Assert.Single(results, result => result is DuplicateApiKeyException);
        Assert.Single(await store.ListAsync());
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
    public async Task Undecryptable_rows_are_skipped_but_not_disabled_and_reported()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var id = await store.AddAsync("main", Secret);
        await f
            .Services.GetRequiredService<IMySqlDb>()
            .ExecuteAsync("UPDATE api_keys SET encrypted_key = 'garbage' WHERE id = @id", new { id });

        Assert.Empty(await store.ListUsableAsync());
        var rec = Assert.Single(await store.ListAsync());
        Assert.True(rec.Enabled);
        Assert.False(rec.Invalid);
        Assert.True(rec.Undecryptable);
    }

    [Fact]
    public async Task Wrong_master_key_never_disables_stored_keys_and_the_right_key_works_again()
    {
        var otherKey = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());
        using var first = EmptyConfigFactory();
        await first.Services.GetRequiredService<ApiKeyStore>().AddAsync("main", Secret);

        using (
            var second = new SiteFactory()
                .WithConfig("MightPulse:ApiKey", "")
                .WithConfig("ConnectionStrings:Default", first.DefaultConnectionString)
                .WithConfig("Secrets:MasterKey", otherKey)
        )
        {
            var store = second.Services.GetRequiredService<ApiKeyStore>();
            Assert.Empty(await store.ListUsableAsync());
            var rec = Assert.Single(await store.ListAsync());
            Assert.True(rec.Undecryptable);

            var db = second.Services.GetRequiredService<IMySqlDb>();
            Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT enabled FROM api_keys"));
            Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT invalid FROM api_keys"));

            var owner = await Kingshot_Utils.Tests.Admin.AdminSession.SignedInAsync(second);
            var html = await (await owner.GetAsync("/admin/keys")).Content.ReadAsStringAsync();
            Assert.Contains("data-key-state=\"undecryptable\"", html);
            Assert.DoesNotContain(Secret, html);
        }

        var back = first.Services.GetRequiredService<ApiKeyStore>();
        Assert.Equal(Secret, Assert.Single(await back.ListUsableAsync()).Secret);
        Assert.False(Assert.Single(await back.ListAsync()).Undecryptable);
    }

    [Fact]
    public async Task Importer_does_not_reimport_after_the_key_was_deleted()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var importer = new ApiKeyImporter(store, ConfigWith(Secret), f.Services.GetRequiredService<IMySqlDb>());

        Assert.True(await importer.ImportIfEmptyAsync());
        await store.DeleteAsync(Assert.Single(await store.ListAsync()).Id);

        Assert.False(await importer.ImportIfEmptyAsync());
        Assert.Empty(await store.ListAsync());
    }

    [Fact]
    public async Task Importer_marks_done_when_keys_already_exist()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var importer = new ApiKeyImporter(store, ConfigWith(Secret), f.Services.GetRequiredService<IMySqlDb>());
        var id = await store.AddAsync("manual", "kss_manualkey12345678");

        Assert.False(await importer.ImportIfEmptyAsync()); // an existing install: keys present, so the import counts as done
        await store.DeleteAsync(id);
        Assert.False(await importer.ImportIfEmptyAsync());
        Assert.Empty(await store.ListAsync());
    }

    [Fact]
    public async Task Importer_imports_once_when_empty()
    {
        using var f = EmptyConfigFactory();
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var importer = new ApiKeyImporter(store, ConfigWith(Secret), f.Services.GetRequiredService<IMySqlDb>());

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
        var importer = new ApiKeyImporter(store, ConfigWith(" "), f.Services.GetRequiredService<IMySqlDb>());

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
