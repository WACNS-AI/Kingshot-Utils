using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Components;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.SitePages;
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
            return Task.FromResult(alliance is null ? null : alliance with { Title = tag, EntityId = kid + "/" + tag });
        }
    }

    private sealed class FailingSource : IShareCardSource
    {
        public Task<ShareCardFields?> PlayerAsync(string governorId, CancellationToken ct) => throw new InvalidOperationException("db down");

        public Task<ShareCardFields?> AllianceAsync(int kid, string tag, CancellationToken ct) => throw new InvalidOperationException("db down");
    }

    private sealed class ThrowingGate : IShareCardGate
    {
        public Task<bool> AnonymousAllowedAsync(string featureKey, CancellationToken ct) => throw new InvalidOperationException("store down");
    }

    /// <summary>Wraps the real painter: counts drawings and how many run at once; can hold a drawing until released.</summary>
    private sealed class SpyPainter(IShareCardPainter inner) : IShareCardPainter
    {
        private int _count;
        private int _running;
        public int MaxRunning;
        public readonly ManualResetEventSlim Release = new(true);
        public int Count => Volatile.Read(ref _count);

        public byte[] Render(ShareCardFields fields)
        {
            Interlocked.Increment(ref _count);
            var now = Interlocked.Increment(ref _running);
            int seen;
            while ((seen = Volatile.Read(ref MaxRunning)) < now && Interlocked.CompareExchange(ref MaxRunning, now, seen) != seen) { }
            try
            {
                Release.Wait();
                return inner.Render(fields);
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }
    }

    private sealed class FakeGate(bool allowed, bool preview = false) : IShareCardGate
    {
        public Task<bool> AnonymousAllowedAsync(string featureKey, CancellationToken ct) => Task.FromResult(allowed);

        public Task<bool> IsPreviewAsync(string featureKey, CancellationToken ct) => Task.FromResult(preview);
    }

    private sealed class FakeSettings(SiteSettings? settings = null) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(settings ?? new SiteSettings());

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

    private static readonly ShareCardFields Player = new("player", "7", "Nova", "ABC", 12, "Power", "9.1M");
    private static readonly ShareCardFields Alliance = new("alliance", "12/ABC", "Alliance", "ABC", 12, "Power", "120M");

    private ShareCardProducer? _producer;
    private SpyPainter? _spy;
    private SpyPainter Spy => _spy ??= new SpyPainter(_renderer);

    private ShareCardController Controller(IShareCardSource source, bool gate = true, IShareCardGate? gateOverride = null, SiteSettings? siteSettings = null)
    {
        var settings = new SafeSiteSettings(new FakeSettings(siteSettings), NullLogger<SafeSiteSettings>.Instance);
        _producer ??= new ShareCardProducer(Spy, new ShareCardCache(_cacheDir, _time));
        return new ShareCardController(source, gateOverride ?? new FakeGate(gate), _producer, settings, new FakeEnv())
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

    [Fact]
    public async Task The_require_sign_in_switch_gives_the_default_image_and_reads_nothing()
    {
        var source = new FakeSource(Player, Alliance);
        var c = Controller(source, siteSettings: new SiteSettings { RequireSignIn = true });

        var player = AsPng(await c.Player("7", default));
        var alliance = AsPng(await c.Alliance(12, "ABC", default));

        Assert.Equal(File.ReadAllBytes(DefaultPng), player.FileContents);
        Assert.Equal(File.ReadAllBytes(DefaultPng), alliance.FileContents);
        Assert.Equal(0, source.Calls);
        Assert.False(Directory.Exists(_cacheDir) && Directory.GetFiles(_cacheDir).Length > 0);
    }

    [Fact]
    public async Task Behind_the_wall_a_preview_audience_still_serves_the_real_card()
    {
        var source = new FakeSource(Player, Alliance);
        var c = Controller(source, gateOverride: new FakeGate(allowed: true, preview: true), siteSettings: new SiteSettings { RequireSignIn = true });

        var player = AsPng(await c.Player("7", default));

        Assert.NotEqual(File.ReadAllBytes(DefaultPng), player.FileContents);
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task Behind_the_wall_a_feature_that_is_not_at_preview_keeps_the_default_image()
    {
        var source = new FakeSource(Player, Alliance);
        var c = Controller(source, gateOverride: new FakeGate(allowed: true, preview: false), siteSettings: new SiteSettings { RequireSignIn = true });

        Assert.Equal(File.ReadAllBytes(DefaultPng), AsPng(await c.Player("7", default)).FileContents);
        Assert.Equal(0, source.Calls);
    }

    [Fact]
    public async Task The_og_routes_are_rate_limited_with_the_images_policy()
    {
        foreach (var name in new[] { nameof(ShareCardController.Player), nameof(ShareCardController.Alliance) })
        {
            var attr = typeof(ShareCardController).GetMethod(name)!.GetCustomAttributes(true).OfType<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>().Concat(
                typeof(ShareCardController).GetCustomAttributes(true).OfType<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()).FirstOrDefault();
            Assert.Equal(LiveApiRateLimiting.ImagesPolicyName, attr?.PolicyName);
        }

        await Task.CompletedTask;
    }

    [Fact]
    public async Task The_card_draws_the_site_name_and_a_renamed_site_is_a_new_cache_entry()
    {
        var source = new FakeSource(Player, null);
        var first = AsPng(await Controller(source, siteSettings: new SiteSettings { SiteName = "Alpha Hub" }).Player("7", default));
        var again = AsPng(await Controller(source, siteSettings: new SiteSettings { SiteName = "Alpha Hub" }).Player("7", default));
        var renamed = AsPng(await Controller(source, siteSettings: new SiteSettings { SiteName = "Beta Hub" }).Player("7", default));

        Assert.Equal(first.FileContents, again.FileContents);
        Assert.NotEqual(first.FileContents, renamed.FileContents);
        Assert.Equal(2, Spy.Count);
        Assert.Equal(2, Directory.GetFiles(_cacheDir).Length);
    }

    [Fact]
    public async Task A_card_that_cannot_get_a_drawing_slot_in_time_gets_the_default_image()
    {
        // One slot, held by another drawing: the waiting visitor gets the default image instead of a pile-up.
        var settings = new SiteSettings { ShareCardRenderSlots = 1, LiveWaitSeconds = 1 };
        Spy.Release.Reset();
        try
        {
            var busy = Controller(new FakeSource(Player with { EntityId = "other", Title = "Other" }, null), siteSettings: settings);
            _ = busy.Player("1", default);
            await Task.Delay(300);

            var waiting = Controller(new FakeSource(Player, null), siteSettings: settings);
            var started = DateTime.UtcNow;
            var result = AsPng(await waiting.Player("7", default));

            Assert.Equal(File.ReadAllBytes(DefaultPng), result.FileContents);
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
        }
        finally
        {
            Spy.Release.Set();
            // The timed-out cards are still drawn for the cache; let them finish before the renderer is disposed.
            for (var i = 0; i < 100 && (!Directory.Exists(_cacheDir) || Directory.GetFiles(_cacheDir, "*.png").Length < 2); i++)
                await Task.Delay(50);
        }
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

        _time.Advance(TimeSpan.FromMinutes(5));
        var second = AsPng(await c.Player("7", default));

        Assert.Equal(first.FileContents, second.FileContents);
        Assert.Equal(1, Spy.Count); // drawn once
        Assert.Single(Directory.GetFiles(_cacheDir));
    }

    [Fact]
    public async Task Cache_entry_older_than_max_age_is_drawn_again()
    {
        var c = Controller(new FakeSource(Player, null));
        await c.Player("7", default);

        _time.Advance(TimeSpan.FromHours(new SiteSettings().ShareCardMaxAgeHours + 1));
        await c.Player("7", default);

        Assert.Equal(2, Spy.Count);
    }

    [Fact]
    public async Task Every_spelling_of_one_entity_shares_one_file_and_one_drawing()
    {
        // The store answers with the row's own identity whatever spelling was asked for.
        var c = Controller(new FakeSource(Player, null));
        foreach (var id in new[] { "7", "007", "0007" })
            AsPng(await c.Player(id, default));
        Assert.Equal(1, Spy.Count);
        Assert.Single(Directory.GetFiles(_cacheDir));

        var rowAlliance = Alliance with { Title = "Alliance" };
        var fixedSource = new SameRowSource(rowAlliance);
        var a = Controller(fixedSource);
        foreach (var tag in new[] { "ABC", "abc", "ábc", "AbC" })
            AsPng(await a.Alliance(12, tag, default));
        Assert.Equal(2, Spy.Count); // the alliance once more
        Assert.Equal(2, Directory.GetFiles(_cacheDir).Length);
    }

    private sealed class SameRowSource(ShareCardFields alliance) : IShareCardSource
    {
        public Task<ShareCardFields?> PlayerAsync(string governorId, CancellationToken ct) => Task.FromResult<ShareCardFields?>(null);

        public Task<ShareCardFields?> AllianceAsync(int kid, string tag, CancellationToken ct) => Task.FromResult<ShareCardFields?>(alliance);
    }

    [Fact]
    public async Task Simultaneous_misses_for_one_card_draw_it_once()
    {
        var cache = new ShareCardCache(_cacheDir, _time);
        var producer = new ShareCardProducer(Spy, cache);
        Spy.Release.Reset();

        var requests = Enumerable.Range(0, 8).Select(_ => producer.GetAsync(Player, TimeSpan.FromHours(1), 1 << 20, 2, default)).ToArray();
        await Task.Delay(300); // all eight are waiting on the one drawing
        Spy.Release.Set();
        var results = await Task.WhenAll(requests);

        Assert.Equal(1, Spy.Count);
        Assert.All(results, r => Assert.Equal(results[0], r));
    }

    [Fact]
    public async Task Drawings_at_once_follow_the_slots_setting()
    {
        var producer = new ShareCardProducer(Spy, new ShareCardCache(_cacheDir, _time));
        Spy.Release.Reset();

        var requests = Enumerable.Range(0, 4).Select(i => producer.GetAsync(Player with { EntityId = "p" + i, Title = "P" + i }, TimeSpan.FromHours(1), 1 << 20, 1, default)).ToArray();
        await Task.Delay(300);
        Spy.Release.Set();
        await Task.WhenAll(requests);

        Assert.Equal(4, Spy.Count);
        Assert.Equal(1, Spy.MaxRunning);
    }

    [Fact]
    public async Task A_failing_store_or_gate_gets_the_default_image_not_a_500()
    {
        var bad = AsPng(await Controller(new FailingSource()).Player("7", default));
        var badGate = AsPng(await Controller(new FakeSource(Player, null), gateOverride: new ThrowingGate()).Alliance(12, "ABC", default));

        Assert.Equal(File.ReadAllBytes(DefaultPng), bad.FileContents);
        Assert.Equal(File.ReadAllBytes(DefaultPng), badGate.FileContents);
    }

    [Fact]
    public void Eviction_sweeps_stale_tmp_files()
    {
        Directory.CreateDirectory(_cacheDir);
        var stale = Path.Combine(_cacheDir, "old.tmp");
        var fresh = Path.Combine(_cacheDir, "new.tmp");
        File.WriteAllBytes(stale, [1]);
        File.WriteAllBytes(fresh, [1]);
        File.SetLastWriteTimeUtc(stale, _time.GetUtcNow().UtcDateTime - TimeSpan.FromHours(3));
        File.SetLastWriteTimeUtc(fresh, _time.GetUtcNow().UtcDateTime);

        new ShareCardCache(_cacheDir, _time).Put("k", new byte[10], 1000);

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh)); // a write in progress is left alone
    }

    [Fact]
    public async Task The_anonymous_gate_follows_the_features_audience()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<FeatureAccessStore>();
        var gate = new AnonymousShareCardGate(store);

        await store.SaveAsync("player.lookup", Audiences.Everyone);
        Assert.True(await gate.AnonymousAllowedAsync("player.lookup", default));
        foreach (var audience in new[] { Audiences.SignedIn, Audiences.Owner, Audiences.Off })
        {
            await store.SaveAsync("player.lookup", audience);
            Assert.False(await gate.AnonymousAllowedAsync("player.lookup", default), audience);
        }

        Assert.False(await gate.AnonymousAllowedAsync("no.such.feature", default));
    }

    [Fact]
    public async Task The_search_source_finds_unknown_and_removed_and_odd_ids()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("INSERT INTO search_players (governor_id, uid, nick_name, kid, alliance_tag, power, updated_utc) VALUES (7, 70, 'Nova', 12, 'ABC', 123400000, UTC_TIMESTAMP()), (8, 80, 'Gone', 12, 'ABC', 5, UTC_TIMESTAMP())");
        await db.ExecuteAsync("INSERT INTO search_alliances (kid, tag, aid, name, power, member_count, updated_utc) VALUES (12, 'ABC', 1, 'Alpha', 900000, 30, UTC_TIMESTAMP())");
        await db.ExecuteAsync("INSERT INTO player_removals (governor_id, uid, removed_utc) VALUES ('8', '80', UTC_TIMESTAMP())");
        var source = new SearchShareCardSource(db, f.Services.GetRequiredService<Kingshot_Utils.Features.Privacy.IPlayerPrivacy>());

        var player = await source.PlayerAsync("007", default); // leading zeros: the same player
        Assert.NotNull(player);
        Assert.Equal("7", player!.EntityId);
        Assert.Equal(("Nova", "ABC", 12, "123.4M"), (player.Title, player.Tag, player.Kid, player.HeadlineValue));
        Assert.Null(await source.PlayerAsync("8", default)); // on the removal list
        Assert.Null(await source.PlayerAsync("999", default)); // unknown
        foreach (var odd in new[] { "", "abc", "-1", "7; DROP TABLE x", "99999999999999999999", "٧" })
            Assert.Null(await source.PlayerAsync(odd, default));

        var alliance = await source.AllianceAsync(12, "abc", default); // another spelling of the tag
        Assert.NotNull(alliance);
        Assert.Equal(("12/ABC", "Alpha"), (alliance!.EntityId, alliance.Title));
        Assert.Null(await source.AllianceAsync(12, "NOPE", default));
        Assert.Null(await source.AllianceAsync(13, "ABC", default));
        Assert.Null(await source.AllianceAsync(12, "%", default));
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
        foreach (var type in new[] { typeof(ShareCardController), typeof(ShareCardProducer), typeof(SearchShareCardSource), typeof(AnonymousShareCardGate), typeof(ShareCardRenderer), typeof(ShareCardCache) })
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

    [Theory]
    [InlineData("/players/7", "https://kingshot.example/players/7")]
    [InlineData("players/7", "https://kingshot.example/players/7")]
    [InlineData("file:///players/7", "https://kingshot.example/file:///players/7")] // how Linux parses "/players/7": never kept
    [InlineData("https://other.example/x", "https://other.example/x")]
    [InlineData("http://other.example/x", "http://other.example/x")]
    public void Share_links_keep_only_web_addresses_and_join_site_paths_to_the_origin(string pageUrl, string expected) =>
        Assert.Equal(expected, ShareLinks.Absolute(pageUrl, "https", "kingshot.example", ""));

    [Fact]
    public void Share_links_respect_the_path_base() =>
        Assert.Equal("https://kingshot.example/app/players/7", ShareLinks.Absolute("/players/7", "https", "kingshot.example", "/app"));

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
        Assert.Matches(@"<h2 class=""k-pass__name"" dir=""auto"" style=""view-transition-name:k-hero-player-7-n"">مريم</h2>", html);
        Assert.Contains("view-transition-name:k-hero-player-7-a", html);
        Assert.Contains("ABC", html);
        Assert.Contains("9.1M", html);
        Assert.Contains("<svg", Regex.Match(html, @"<div class=""k-pass__qr"".*?</div>", RegexOptions.Singleline).Value);
        Assert.Matches(@"data-share=""http://[^""/]+/players/7""", html);
    }
}
