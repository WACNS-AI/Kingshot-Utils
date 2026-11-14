using Kingshot_Utils.Secrets;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Secrets;

public class SecretProtectorTests
{
    [Fact]
    public void Round_trips_arabic_text()
    {
        using var f = new SiteFactory();
        var p = f.Services.GetRequiredService<ISecretProtector>();
        var cipher = p.Protect(SecretPurposes.MightPulseKey, "مفتاح سري ١٢٣");
        Assert.DoesNotContain("مفتاح", cipher);
        Assert.Equal("مفتاح سري ١٢٣", p.Unprotect(SecretPurposes.MightPulseKey, cipher));
    }

    [Theory]
    [InlineData(48)]
    [InlineData(64)]
    public void Master_keys_longer_than_32_bytes_round_trip(int length)
    {
        using var f = new SiteFactory().WithConfig(
            "Secrets:MasterKey",
            Convert.ToBase64String(Enumerable.Repeat((byte)9, length).ToArray())
        );
        var p = f.Services.GetRequiredService<ISecretProtector>();
        Assert.Equal("سر", p.Unprotect(SecretPurposes.MightPulseKey, p.Protect(SecretPurposes.MightPulseKey, "سر")));
    }

    [Fact]
    public void Wrong_purpose_returns_null()
    {
        using var f = new SiteFactory();
        var p = f.Services.GetRequiredService<ISecretProtector>();
        var cipher = p.Protect(SecretPurposes.MightPulseKey, "abc");
        Assert.Null(p.Unprotect(SecretPurposes.OAuthClientSecret, cipher));
    }

    [Fact]
    public void Garbage_returns_null()
    {
        using var f = new SiteFactory();
        Assert.Null(f.Services.GetRequiredService<ISecretProtector>().Unprotect(SecretPurposes.MightPulseKey, "garbage"));
    }
}
