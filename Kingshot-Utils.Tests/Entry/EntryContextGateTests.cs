using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.Entry;

/// <summary>A remembered kingdom or alliance the visitor may not open is dropped, falling through to the site's home.</summary>
public class EntryContextGateTests
{
    private sealed class MemorySettings(SiteSettings s) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(s);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Access(bool browseOther, bool allianceLookup) : IAccessService
    {
        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) =>
            Task.FromResult<FeatureGate>(CanSync(featureKey) ? new FeatureGate.Allowed() : new FeatureGate.Hidden());

        public Task<bool> CanAsync(string featureKey, CancellationToken ct = default) => Task.FromResult(CanSync(featureKey));

        private bool CanSync(string key) => key == BrowseOtherGate.Feature ? browseOther : key != "alliance.lookup" || allianceLookup;
    }

    private static EntryContext Make(bool browseOther, bool allianceLookup, string cookie)
    {
        var site = new SiteSettings { HomeKingdomId = 1241, HomeAllianceTag = "ABC", RecallEnabled = true };
        var settings = new MemorySettings(site);
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = $"{KcLastCookie.Name}={cookie}";
        var access = new Access(browseOther, allianceLookup);
        var gate = new BrowseOtherGate(access, new SafeSiteSettings(settings, NullLogger<SafeSiteSettings>.Instance));
        var homes = new HomeKingdomResolver(settings, new CurrentVisitor(null), new UserHomeStore(null!));
        return new EntryContext(new HttpContextAccessor { HttpContext = http }, homes, settings, gate, access);
    }

    private static string Cookie(int kid, (int, string)? alliance) => KcLastCookie.Format(kid, alliance);

    [Fact]
    public async Task Remembered_kingdom_is_used_when_browsing_is_allowed()
    {
        var entry = Make(browseOther: true, allianceLookup: true, Cookie(77, null));
        var k = await entry.KingdomAsync(default);
        Assert.Equal(new EntryKingdom(77, EntrySource.Remembered), k);
    }

    [Fact]
    public async Task Remembered_kingdom_blocked_by_the_browse_gate_falls_back_to_the_site()
    {
        var entry = Make(browseOther: false, allianceLookup: true, Cookie(77, null));
        var k = await entry.KingdomAsync(default);
        Assert.Equal(new EntryKingdom(1241, EntrySource.Site), k);
    }

    [Fact]
    public async Task Remembered_alliance_is_used_when_lookup_is_allowed_and_its_kingdom_open()
    {
        var entry = Make(browseOther: true, allianceLookup: true, Cookie(77, (88, "XYZ")));
        var a = await entry.AllianceAsync(default);
        Assert.Equal(new EntryAlliance(88, "XYZ", EntrySource.Remembered), a);
    }

    [Fact]
    public async Task Remembered_alliance_is_dropped_when_lookup_is_not_allowed()
    {
        var entry = Make(browseOther: true, allianceLookup: false, Cookie(77, (88, "XYZ")));
        var a = await entry.AllianceAsync(default);
        Assert.Equal(EntrySource.Site, a?.Source);
    }

    [Fact]
    public async Task Remembered_alliance_in_a_blocked_kingdom_is_dropped()
    {
        var entry = Make(browseOther: false, allianceLookup: true, Cookie(77, (88, "XYZ")));
        var a = await entry.AllianceAsync(default);
        Assert.Equal(EntrySource.Site, a?.Source);
    }
}
