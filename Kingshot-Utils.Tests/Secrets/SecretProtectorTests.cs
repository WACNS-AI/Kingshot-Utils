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
