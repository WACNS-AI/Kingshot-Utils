using Kingshot_Utils.Data;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Secrets;

public class KeyRingEncryptionTests
{
    [Fact]
    public async Task Key_ring_rows_are_encrypted_under_the_master_key()
    {
        using var f = new SiteFactory();
        f.Services.GetRequiredService<ISecretProtector>().Protect(SecretPurposes.MightPulseKey, "x");

        var rows = await f.Services.GetRequiredService<IMySqlDb>().QueryAsync<string>("SELECT xml FROM data_protection_keys");
        Assert.NotEmpty(rows);
        Assert.All(
            rows,
            xml =>
            {
                Assert.DoesNotContain("<masterKey", xml);
                Assert.Contains("encryptedSecret", xml);
                Assert.Contains("<encryptedKey", xml);
            }
        );
    }

    [Fact]
    public void Second_factory_with_different_master_key_cannot_unprotect()
    {
        using var first = new SiteFactory();
        var cipher = first.Services.GetRequiredService<ISecretProtector>().Protect(SecretPurposes.MightPulseKey, "top secret");

        var otherKey = Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray());
        using var second = new SiteFactory()
            .WithConfig("ConnectionStrings:Default", first.DefaultConnectionString)
            .WithConfig("Secrets:MasterKey", otherKey);

        Assert.Null(second.Services.GetRequiredService<ISecretProtector>().Unprotect(SecretPurposes.MightPulseKey, cipher));
    }

    [Fact]
    public void Second_factory_with_same_master_key_can_unprotect()
    {
        using var first = new SiteFactory();
        var cipher = first.Services.GetRequiredService<ISecretProtector>().Protect(SecretPurposes.MightPulseKey, "top secret");

        using var second = new SiteFactory().WithConfig("ConnectionStrings:Default", first.DefaultConnectionString);

        Assert.Equal("top secret", second.Services.GetRequiredService<ISecretProtector>().Unprotect(SecretPurposes.MightPulseKey, cipher));
    }
}
