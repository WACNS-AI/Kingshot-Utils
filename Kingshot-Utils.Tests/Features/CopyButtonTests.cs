using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>Ids players type into the game get a copy button next to them.</summary>
public class CopyButtonTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static async Task<string> GetAsync(SiteFactory f, string url, string? culture = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (culture is not null)
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var res = await f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }).SendAsync(req);
        return await res.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task Profile_ids_have_copy_buttons()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        using var f = FactoryWith(fake);
        // Coordinates are for signed-in visitors by default; open them so the anonymous test page shows them.
        await f.Services.GetRequiredService<Kingshot_Utils.Features.Access.FeatureAccessStore>().SaveAsync("player.location", "everyone");

        var html = await GetAsync(f, "/players/183828662");

        Assert.Contains("class=\"copy-btn\" data-copy=\"183828662\"", html);
        Assert.Contains("data-copy=\"X:470 Y:502\"", html);
        Assert.Contains("aria-label=\"Copy 183828662\"", html);
        Assert.Contains("id=\"copy-status\"", html);
        Assert.Contains("data-copied=\"Copied\"", html);
    }

    [Fact]
    public async Task Roster_ids_have_copy_buttons()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        using var f = FactoryWith(fake);

        var html = await GetAsync(f, "/alliances/1241/NAM");

        var first = TestFixtures.Load<AllianceDto>("alliance_full.json").Members![0].GovernorId!.Value;
        Assert.Contains($"data-copy=\"{first}\"", html);
    }

    [Fact]
    public async Task Copy_buttons_render_in_arabic()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        using var f = FactoryWith(fake);

        var html = await GetAsync(f, "/players/183828662", "ar");

        Assert.Contains("aria-label=\"نسخ 183828662\"", html);
        Assert.Contains("data-copied=\"تم النسخ\"", html);
    }
}
