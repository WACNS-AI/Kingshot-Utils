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

namespace Kingshot_Utils.Tests.LowData;

/// <summary>Every picture a visitor's data pays for is cut in low-data mode, and the name or initial that stands in keeps its accessible name.</summary>
public sealed class LowDataImageTests
{
    private static readonly string Hash = new('b', 40);

    private static async Task<string> RenderAsync(SiteFactory site, string view, object model, bool saveData)
    {
        using var scope = site.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        if (saveData)
            http.Request.Headers["Save-Data"] = "on";
        var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var found = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>().GetView(null, view, isMainPage: false);
        Assert.True(found.Success, view);
        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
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

    public static TheoryData<string, object> Pictures() =>
        new()
        {
            { "~/Views/Shared/K/_GameArt.cshtml", new GameArtVm(KGameArtKind.Hero, "Amadeus", Hash, 5, 64) },
            { "~/Views/Shared/K/_Avatar.cshtml", new KAvatarVm("https://cdn.example/a.png", "Zoe", 40) },
            { "~/Views/Shared/K/_Row.cshtml", new KRowVm("/kingdoms/1", new KAvatarVm("https://cdn.example/b.png", "Kingdom 1", 44), "Kingdom 1", null, null, null) },
            { "~/Views/Shared/_ProfileImage.cshtml", ("https://cdn.example/c.png", "k-avatar", true) },
            { "~/Views/Shared/_ProfileImage.cshtml", ("https://cdn.example/c.png", "k-avatar", false) },
        };

    [Theory]
    [MemberData(nameof(Pictures))]
    public async Task A_picture_is_downloaded_normally_and_never_in_low_data(string view, object model)
    {
        using var site = new SiteFactory();

        var normal = await RenderAsync(site, view, model, saveData: false);
        var low = await RenderAsync(site, view, model, saveData: true);

        Assert.Contains("<img", normal);
        Assert.DoesNotContain("<img", low);
        Assert.DoesNotContain("cdn.example", low.Replace("href=\"https://cdn.example/c.png\"", "")); // only the enlarge link may name the image
        Assert.DoesNotContain("/img/" + Hash, low);
    }

    [Fact]
    public async Task Game_art_keeps_its_accessible_name_as_a_monogram()
    {
        using var site = new SiteFactory();

        var low = await RenderAsync(site, "~/Views/Shared/K/_GameArt.cshtml", new GameArtVm(KGameArtKind.Hero, "Amadeus", Hash, 5, 64), saveData: true);

        Assert.Contains("role=\"img\"", low);
        Assert.Contains("aria-label=\"Amadeus, Legendary\"", low);
        Assert.Contains(">AM</span>", low);
    }

    [Fact]
    public async Task A_profile_image_stays_one_tap_away_where_the_full_view_is_allowed()
    {
        using var site = new SiteFactory();

        var allowed = await RenderAsync(site, "~/Views/Shared/_ProfileImage.cshtml", ("https://cdn.example/c.png", "k-avatar", true), saveData: true);
        var refused = await RenderAsync(site, "~/Views/Shared/_ProfileImage.cshtml", ("https://cdn.example/c.png", "k-avatar", false), saveData: true);

        Assert.Contains("data-full-image", allowed);
        Assert.Contains("View full image", allowed);
        Assert.DoesNotContain("<a ", refused);
    }
}
