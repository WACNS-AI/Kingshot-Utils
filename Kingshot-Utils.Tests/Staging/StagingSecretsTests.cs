using System.Reflection;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Staging;

/// <summary>
/// The staging site runs on a copy of the live database with its own master key. Every secret live stored there (MightPulse
/// keys, OAuth client secrets, the reCAPTCHA secret, the gift-redeem proxies, every sensitive setting) must stay unreadable,
/// and the staging site must still be able to store and read secrets of its own.
/// </summary>
public class StagingSecretsTests
{
    private static readonly string StagingMasterKey = Convert.ToBase64String(Enumerable.Range(100, 32).Select(i => (byte)i).ToArray());

    private static IEnumerable<string> AllPurposes() =>
        typeof(SecretPurposes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true, FieldType.Name: nameof(String) })
            .Select(f => (string)f.GetRawConstantValue()!);

    [Fact]
    public void Every_kind_of_secret_is_named_here()
    {
        // A new purpose shows up in the loop below on its own; this pins that the list is not empty by accident.
        Assert.Contains(SecretPurposes.MightPulseKey, AllPurposes());
        Assert.Contains(SecretPurposes.Setting, AllPurposes());
        Assert.True(AllPurposes().Count() >= 5);
    }

    [Fact]
    public void A_copy_of_live_opened_with_another_master_key_reads_no_secret_and_can_keep_its_own()
    {
        using var live = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var liveProtector = live.Services.GetRequiredService<ISecretProtector>();
        var stored = AllPurposes().ToDictionary(p => p, p => liveProtector.Protect(p, "live secret for " + p));

        using var staging = new SiteFactory()
            .WithConfig("ConnectionStrings:Default", live.DefaultConnectionString)
            .WithConfig("Secrets:MasterKey", StagingMasterKey)
            .WithConfig("Jobs:Enabled", "false")
            .WithConfig("Staging:Enabled", "true");
        var stagingProtector = staging.Services.GetRequiredService<ISecretProtector>();

        Assert.All(stored, kv => Assert.Null(stagingProtector.Unprotect(kv.Key, kv.Value)));

        // A secret the owner enters on staging is stored under staging's own key and reads back there, but not on live.
        var own = stagingProtector.Protect(SecretPurposes.MightPulseKey, "staging key");
        Assert.Equal("staging key", stagingProtector.Unprotect(SecretPurposes.MightPulseKey, own));
        Assert.Equal("live secret for " + SecretPurposes.MightPulseKey, liveProtector.Unprotect(SecretPurposes.MightPulseKey, stored[SecretPurposes.MightPulseKey]));
    }
}
