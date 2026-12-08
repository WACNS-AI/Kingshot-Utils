using System.Globalization;
using System.Net;
using System.Text.Json;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Localization;

[Collection(NumberStylesCollection.Name)]
public class LanguageNumberStylesTests : IDisposable
{
    public LanguageNumberStylesTests() => NumberStylesCollection.RestoreDefault();

    public void Dispose() => NumberStylesCollection.RestoreDefault();

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static IReadOnlyDictionary<string, NumberStyle> Styles(string text) => LanguageNumberStyles.Parse(Json(text));

    [Fact]
    public void The_default_setting_gives_Arabic_a_dot_and_a_comma_on_every_format()
    {
        var def = (JsonElement)SettingsCatalog.Find("i18n.number_styles").Default;
        var ar = LanguageNumberStyles.For(CultureInfo.GetCultureInfo("ar"), LanguageNumberStyles.Parse(def));

        Assert.Equal("1,234,567", 1234567.ToString("N0", ar));
        Assert.Equal("1,234.5", 1234.5.ToString("N1", ar));
        Assert.Equal("-5", (-5).ToString(ar));
        Assert.Equal("-5.5", (-5.5).ToString("0.0", ar));
        Assert.Equal(".", ar.NumberFormat.PercentDecimalSeparator);
    }

    [Fact]
    public void A_language_without_an_entry_keeps_the_culture_as_it_is()
    {
        var en = CultureInfo.GetCultureInfo("en");

        Assert.Same(en, LanguageNumberStyles.For(en, Styles("""{"ar":{"digits":"latin","decimal":".","group":",","negative":"-"}}""")));
    }

    [Fact]
    public void A_style_applies_to_the_regional_cultures_of_its_language_and_clones_are_cached()
    {
        var styles = Styles("""{"fr":{"digits":"latin","decimal":",","group":" ","negative":"-"}}""");
        var a = LanguageNumberStyles.For(CultureInfo.GetCultureInfo("fr-CA"), styles);
        var b = LanguageNumberStyles.For(CultureInfo.GetCultureInfo("fr-CA"), styles);

        Assert.Same(a, b);
        Assert.Equal("1 234,5", 1234.5.ToString("N1", a));
    }

    [Fact]
    public void Display_helpers_and_raw_formats_agree_inside_a_request_culture_and_outside_one()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar");
            Assert.Equal("2,245", NumberHtmlExtensions.Exact(2245));

            var styled = LanguageNumberStyles.For(CultureInfo.GetCultureInfo("ar"), LanguageNumberStyles.Active);
            CultureInfo.CurrentCulture = styled;
            Assert.Equal("2,245", NumberHtmlExtensions.Exact(2245));
            Assert.Equal("2,245", 2245.ToString("N0"));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("""{"ar":{"digits":"native","decimal":".","group":",","negative":"-"}}""", LanguageNumberStyles.ErrNativeLater)]
    [InlineData("""{"ar":{"digits":"latin","decimal":".","group":".","negative":"-"}}""", LanguageNumberStyles.ErrShape)]
    [InlineData("""{"ar":{"digits":"latin","decimal":"","group":",","negative":"-"}}""", LanguageNumberStyles.ErrShape)]
    [InlineData("""{"not a code":{"digits":"latin","decimal":".","group":",","negative":"-"}}""", LanguageNumberStyles.ErrShape)]
    [InlineData("""["ar"]""", LanguageNumberStyles.ErrShape)]
    [InlineData("""{"ar":"latin"}""", LanguageNumberStyles.ErrShape)]
    [InlineData("""{"ar":{"digits":"latin","decimal":".","group":",","negative":"-"},"fr":{"digits":"latin","decimal":",","group":" ","negative":"-"}}""", null)]
    public void Saving_checks_the_shape_and_rejects_native_digits(string json, string? error) =>
        Assert.Equal(error, LanguageNumberStyles.Validate(Json(json)));

    [Fact]
    public async Task The_catalog_refuses_native_digits_and_accepts_a_second_language()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISettings>();

        var native = await settings.SetAsync("i18n.number_styles", """{"ar":{"digits":"native","decimal":".","group":",","negative":"-"}}""", "test");
        Assert.False(native.Ok);
        Assert.Equal(LanguageNumberStyles.ErrNativeLater, native.ErrorKey);

        var ok = await settings.SetAsync("i18n.number_styles", """{"ar":{"digits":"latin","decimal":".","group":",","negative":"-"},"fr":{"digits":"latin","decimal":",","group":" ","negative":"-"}}""", "test");
        Assert.True(ok.Ok);
    }

    [Fact]
    public async Task A_page_in_Arabic_carries_the_number_style_for_scripts()
    {
        using var f = new SiteFactory();
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var req = new HttpRequestMessage(HttpMethod.Get, "/");
        req.Headers.Add("Cookie", ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar");
        var res = await client.SendAsync(req);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-num-digits=\"latin\"", html);
        Assert.Contains("data-num-decimal=\".\"", html);
        Assert.Contains("data-num-group=\",\"", html);
    }

    [Fact]
    public async Task The_styles_follow_the_setting_in_the_page_for_a_language()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<ISettings>()
            .SetAsync("i18n.number_styles", """{"ar":{"digits":"latin","decimal":",","group":".","negative":"-"}}""", "test");
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var req = new HttpRequestMessage(HttpMethod.Get, "/");
        req.Headers.Add("Cookie", ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar");
        var html = await (await client.SendAsync(req)).Content.ReadAsStringAsync();

        Assert.Contains("data-num-decimal=\",\"", html);
        Assert.Contains("data-num-group=\".\"", html);
    }
}
