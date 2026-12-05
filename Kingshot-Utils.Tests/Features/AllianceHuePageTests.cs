using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.AllianceAccents;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>The alliance page wears the owner's colour for that alliance and links the owner to where it is set.</summary>
public class AllianceHuePageTests
{
    private static async Task<string> BodyAsync(HttpResponseMessage response) => await response.Content.ReadAsStringAsync();

    [Fact]
    public async Task The_page_wrapper_carries_the_alliance_hue_and_only_the_owner_sees_the_colour_link()
    {
        await using var site = await SeededSite.CreateAsync();
        var store = site.Factory.Services.GetRequiredService<AllianceAccentStore>();
        var url = $"/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}";

        var plain = await BodyAsync(await site.Guest().GetAsync(url));
        Assert.DoesNotContain("--k-alliance-hue", plain);
        Assert.DoesNotContain("data-accent-link", plain);

        await store.SetAsync(SeededSite.KingdomId, SeededSite.AllianceTag, 200, CancellationToken.None);

        var guest = await BodyAsync(await site.Guest().GetAsync(url));
        Assert.Contains("style=\"--k-alliance-hue:200\"", guest);
        Assert.DoesNotContain("data-accent-link", guest);

        var owner = await site.OwnerAsync();
        var asOwner = await owner.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, asOwner.StatusCode);
        var html = await BodyAsync(asOwner);
        Assert.Contains("data-accent-link", html);
        Assert.Contains($"href=\"/admin/alliances/{SeededSite.KingdomId}/{SeededSite.AllianceTag}/accent\"", html);
    }
}
