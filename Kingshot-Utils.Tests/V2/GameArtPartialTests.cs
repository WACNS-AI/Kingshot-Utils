using System.Globalization;
using Kingshot_Utils.Components;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>DC-9: <c>K/_GameArt</c> draws a lazy sized image for a stored hash and a labelled monogram for anything else.</summary>
public class GameArtPartialTests
{
    private static readonly string Hash = new('a', 40);

    [Fact]
    public async Task A_stored_image_is_a_lazy_sized_img_with_the_name_and_tier_word_as_alt()
    {
        using var site = new SiteFactory();
        var html = await RenderAsync(site, new GameArtVm(KGameArtKind.Hero, "Amadeus", Hash, 5, 64));

        Assert.Contains("<img class=\"k-gameart__img\" src=\"/img/" + Hash + "\" alt=\"Amadeus, Legendary\" width=\"64\" height=\"64\" loading=\"lazy\"", html);
        Assert.Contains("--k-gameart-tier:var(--k-tier-5)", html);
        Assert.DoesNotContain("k-gameart--mono", html);
    }

    [Fact]
    public async Task No_image_is_a_monogram_with_the_initials_and_an_accessible_name()
    {
        using var site = new SiteFactory();
        var html = await RenderAsync(site, new GameArtVm(KGameArtKind.Hero, "Amadeus", null, 4, 56));

        Assert.Contains("k-gameart--mono", html);
        Assert.Contains("role=\"img\"", html);
        Assert.Contains("aria-label=\"Amadeus, Epic\"", html);
        Assert.Contains(">AM</span>", html);
        Assert.DoesNotContain("<img", html);
    }

    [Theory]
    [InlineData("not-a-hash")]
    [InlineData("https://example.com/a.png")]
    [InlineData("../../x")]
    public async Task Anything_that_is_not_an_image_store_hash_is_never_used_as_a_source(string hash)
    {
        using var site = new SiteFactory();
        var html = await RenderAsync(site, new GameArtVm(KGameArtKind.Hero, "Zoe", hash, 3, 48));

        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("example.com", html);
        Assert.Contains(">ZO</span>", html);
    }

    [Fact]
    public async Task A_hero_with_no_name_is_a_question_mark_called_unknown_hero_and_no_quality_has_a_neutral_ring()
    {
        using var site = new SiteFactory();
        var html = await RenderAsync(site, new GameArtVm(KGameArtKind.Hero, null, null, null, 64));

        Assert.Contains(">?</span>", html);
        Assert.Contains("aria-label=\"Unknown hero\"", html);
        Assert.DoesNotContain("--k-gameart-tier", html);
    }

    [Theory]
    [InlineData("cap")]
    [InlineData("watch")]
    [InlineData("coat")]
    [InlineData("pants")]
    [InlineData("belt")]
    public async Task Gear_without_an_image_draws_a_slot_glyph_not_letters(string slot)
    {
        using var site = new SiteFactory();
        var html = await RenderAsync(site, new GameArtVm(KGameArtKind.Gear, "Gear", null, 3, 32, slot));

        Assert.Contains("<svg class=\"k-gameart__glyph\"", html);
        Assert.DoesNotContain("k-gameart__mark", html);
        Assert.Contains("aria-label=\"Gear, Rare\"", html);
    }

    [Fact]
    public async Task The_names_come_out_in_Arabic_too()
    {
        using var site = new SiteFactory();
        var html = await RenderAsync(site, new GameArtVm(KGameArtKind.Hero, "أماديوس", null, 5, 64), "ar");

        Assert.Contains("aria-label=\"أماديوس, أسطوري\"", html);
        Assert.Contains(">أم</span>", html);
    }

    private static async Task<string> RenderAsync(SiteFactory site, GameArtVm model, string culture = "en")
    {
        using var scope = site.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var found = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>().GetView(null, "~/Views/Shared/K/_GameArt.cshtml", isMainPage: false);
        Assert.True(found.Success);
        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try
        {
            await using var writer = new StringWriter();
            var data = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };
            var context = new ViewContext(actionContext, found.View, data, new TempDataDictionary(http, scope.ServiceProvider.GetRequiredService<ITempDataProvider>()), writer, new HtmlHelperOptions());
            await found.View.RenderAsync(context);
            return writer.ToString();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }
    }
}
