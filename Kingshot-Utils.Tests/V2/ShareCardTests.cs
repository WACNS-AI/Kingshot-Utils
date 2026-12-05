using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Components;
using Kingshot_Utils.Features.ShareCards;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Kingshot_Utils.Tests.V2;

/// <summary>Test-only controller: renders the pass card partial.</summary>
public sealed class PassProbeController : Controller
{
    [HttpGet("/__test/k/pass")]
    public IActionResult Pass() =>
        PartialView("K/_Pass", new KPassVm("player", "مريم", "ABC", 12, null, "Power", "9.1M", "/players/7", "player-7"));
}

public sealed class ShareCardTests : IDisposable
{
    private readonly string _cacheDir = Path.Combine(Path.GetTempPath(), "og-test-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
    private readonly ShareCardRenderer _renderer = new();

    public void Dispose()
    {
        _renderer.Dispose();
        if (Directory.Exists(_cacheDir))
            Directory.Delete(_cacheDir, true);
    }

    private sealed class FakeSource(ShareCardFields? player, ShareCardFields? alliance) : IShareCardSource
    {
        public int Calls;

        public Task<ShareCardFields?> PlayerAsync(string governorId, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(player);
        }

        public Task<ShareCardFields?> AllianceAsync(int kid, string tag, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(alliance is null ? null : alliance with { Title = tag });
        }
    }

    private sealed class FakeGate(bool allowed) : IShareCardGate
    {
        public Task<bool> AnonymousAllowedAsync(string featureKey, CancellationToken ct) => Task.FromResult(allowed);
    }

    private sealed class FakeSettings : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(new SiteSettings());

        public Task SaveAsync(SiteSettings s, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeEnv : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = WebRoot;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "t";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = WebRoot;
        public string EnvironmentName { get; set; } = "Test";
    }

    private static string WebRoot => Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot");

    private static string DefaultPng => Path.Combine(WebRoot, "img", "k", "og-default.png");

    private static readonly ShareCardFields Player = new("player", "Nova", "ABC", 12, "Power", "9.1M");
    private static readonly ShareCardFields Alliance = new("alliance", "Alliance", "ABC", 12, "Power", "120M");

    private ShareCardController Controller(IShareCardSource source, bool gate = true)
    {
        var settings = new SafeSiteSettings(new FakeSettings(), NullLogger<SafeSiteSettings>.Instance);
        return new ShareCardController(source, new FakeGate(gate), _renderer, new ShareCardCache(_cacheDir, _time), settings, new FakeEnv())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private static (int W, int H) Size(byte[] png)
    {
        using var bmp = SKBitmap.Decode(png);
        Assert.NotNull(bmp);
        return (bmp.Width, bmp.Height);
    }

    private static FileContentResult AsPng(IActionResult r) => Assert.IsType<FileContentResult>(r);

    [Fact]
    public async Task Player_card_is_1200x630_png()
    {
        var c = Controller(new FakeSource(Player, null));

        var png = AsPng(await c.Player("7", default));

        Assert.Equal("image/png", png.ContentType);
        Assert.Equal((1200, 630), Size(png.FileContents));
        Assert.Equal("public, max-age=3600", c.Response.Headers.CacheControl.ToString());
        Assert.NotEqual(File.ReadAllBytes(DefaultPng), png.FileContents);
    }

    [Fact]
    public async Task Alliance_card_is_1200x630_png()
    {
        var c = Controller(new FakeSource(null, Alliance));

        var png = AsPng(await c.Alliance(12, "ABC", default));

        Assert.Equal((1200, 630), Size(png.FileContents));
        Assert.Equal("public, max-age=3600", c.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Unknown_or_removed_gets_default_image()
    {
        // The source answers null for an unknown player and for one on the removal list.
        var c = Controller(new FakeSource(null, null));

        var player = AsPng(await c.Player("999", default));
        var alliance = AsPng(await c.Alliance(1, "NOPE", default));

        Assert.Equal(File.ReadAllBytes(DefaultPng), player.FileContents);
        Assert.Equal(File.ReadAllBytes(DefaultPng), alliance.FileContents);
        Assert.Equal("public, max-age=3600", c.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task Gated_page_gets_default_image()
    {
        var source = new FakeSource(Player, Alliance);
        var c = Controller(source, gate: false);

        var player = AsPng(await c.Player("7", default));
        var alliance = AsPng(await c.Alliance(12, "ABC", default));

        Assert.Equal(File.ReadAllBytes(DefaultPng), player.FileContents);
        Assert.Equal(File.ReadAllBytes(DefaultPng), alliance.FileContents);
        Assert.Equal(0, source.Calls); // gated data is never even read
        Assert.False(Directory.Exists(_cacheDir) && Directory.GetFiles(_cacheDir).Length > 0);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("%2F")]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData("../../etc/passwd")]
    [InlineData("وسام")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("\u0000\u202E")]
    [InlineData("😀😀😀")]
    public async Task Odd_tag_characters_are_safe(string tag)
    {
        var c = Controller(new FakeSource(null, Alliance));

        var result = AsPng(await c.Alliance(12, tag, default));

        Assert.Equal((1200, 630), Size(result.FileContents));
        // Whatever the tag, the cache holds only hash-named files inside its own folder.
        Assert.All(Directory.GetFiles(_cacheDir), f => Assert.Matches(@"^alliance-[0-9a-f]{16}-[0-9a-f]{32}\.png$", Path.GetFileName(f)));
        Assert.Equal(Path.GetFullPath(_cacheDir), Path.GetDirectoryName(Path.GetFullPath(Directory.GetFiles(_cacheDir)[0])));
    }

    [Fact]
    public void Urls_encode_the_tag()
    {
        Assert.Equal("/og/player/12345.png", ShareCardUrls.Player("12345"));
        Assert.Equal("/og/alliance/12/A%2FB%25.png", ShareCardUrls.Alliance(12, "A/B%"));
        Assert.Equal("/og/alliance/3/%D9%88%D8%B3%D8%A7%D9%85.png", ShareCardUrls.Alliance(3, "وسام"));
    }

    [Fact]
    public async Task Second_request_is_served_from_cache()
    {
        var c = Controller(new FakeSource(Player, null));
        var first = AsPng(await c.Player("7", default));
        var file = Assert.Single(Directory.GetFiles(_cacheDir));
        var written = File.GetLastWriteTimeUtc(file);

        _time.Advance(TimeSpan.FromMinutes(5));
        var second = AsPng(await c.Player("7", default));

        Assert.Equal(first.FileContents, second.FileContents);
        Assert.Equal(written, File.GetLastWriteTimeUtc(file)); // not drawn and written again
        Assert.Single(Directory.GetFiles(_cacheDir));
    }

    [Fact]
    public async Task Cache_entry_older_than_max_age_is_drawn_again()
    {
        var c = Controller(new FakeSource(Player, null));
        await c.Player("7", default);
        var file = Assert.Single(Directory.GetFiles(_cacheDir));
        var written = File.GetLastWriteTimeUtc(file);

        _time.Advance(TimeSpan.FromHours(new SiteSettings().ShareCardMaxAgeHours + 1));
        await c.Player("7", default);

        Assert.True(File.GetLastWriteTimeUtc(file) > written);
    }

    [Fact]
    public void Cache_evicts_beyond_cap()
    {
        var cache = new ShareCardCache(_cacheDir, _time);
        var bytes = new byte[1000];
        foreach (var key in new[] { "k1", "k2", "k3" })
        {
            cache.Put(key, bytes, maxBytes: 2500);
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Null(cache.TryGet("k1", TimeSpan.FromHours(1))); // the oldest went
        Assert.NotNull(cache.TryGet("k2", TimeSpan.FromHours(1)));
        Assert.NotNull(cache.TryGet("k3", TimeSpan.FromHours(1)));
        Assert.Equal(2, Directory.GetFiles(_cacheDir).Length);
    }

    [Fact]
    public void Never_calls_mightpulse()
    {
        // Cards read stored copies and the search index only: nothing they are built from can reach MightPulse.
        foreach (var type in new[] { typeof(ShareCardController), typeof(SearchShareCardSource), typeof(AnonymousShareCardGate), typeof(ShareCardRenderer), typeof(ShareCardCache) })
        {
            foreach (var p in type.GetConstructors().SelectMany(c => c.GetParameters()))
                Assert.False(p.ParameterType.Namespace?.StartsWith("Kingshot_Utils.MightPulse", StringComparison.Ordinal) == true, $"{type.Name} takes {p.ParameterType.Name}");
        }
    }

    [Fact]
    public void Arabic_name_is_shaped_or_omitted()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Assets", "fonts");
        using var face = SKTypeface.FromFile(Path.Combine(dir, "NotoSansArabic-700.ttf"));
        using var font = new SKFont(face, 64);
        using var shaper = new SKShaper(face);
        const string name = "محمد";

        // HarfBuzz picks joining forms: the glyphs it chooses are not the isolated glyphs a plain cmap lookup gives.
        var shaped = shaper.Shape(name, font).Codepoints.Select(c => (ushort)c).ToArray();
        var plain = font.GetGlyphs(name);
        Assert.NotEqual(plain.Reverse().ToArray(), shaped);
        Assert.NotEqual(plain, shaped);

        // And a card with that name is drawn: its name area differs from a card with no name.
        var withName = _renderer.Render(Player with { Title = name });
        var without = _renderer.Render(Player with { Title = "" });
        Assert.NotEqual(without, withName);
        Assert.Equal((1200, 630), Size(withName));
    }

    [Fact]
    public async Task Pass_card_renders_name_tag_headline_qr_and_share_button()
    {
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddControllersWithViews().AddApplicationPart(typeof(PassProbeController).Assembly));
        var res = await new UserSession(f).GetAsync("/__test/k/pass");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = WebUtility.HtmlDecode(await res.Content.ReadAsStringAsync());

        Assert.Contains("class=\"k-pass\"", html);
        Assert.Contains("data-vt=\"player-7\"", html);
        Assert.Matches(@"<h2 class=""k-pass__name"" dir=""auto"">مريم</h2>", html);
        Assert.Contains("ABC", html);
        Assert.Contains("9.1M", html);
        Assert.Contains("<svg", Regex.Match(html, @"<div class=""k-pass__qr"".*?</div>", RegexOptions.Singleline).Value);
        Assert.Matches(@"data-share=""http://[^""/]+/players/7""", html);
    }
}
