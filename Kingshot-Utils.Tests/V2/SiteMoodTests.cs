using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Mood;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.V2;

/// <summary>The site mood (what tints the aurora) and the aurora's stylesheet and hook.</summary>
public class SiteMoodTests
{
    private static readonly DateTime Now = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Sources : IMoodSources
    {
        public KvkPhase Kvk { get; set; }
        public bool EventOpen { get; set; }
        public DateTime? Gift { get; set; }
        public Exception? Throws { get; set; }
        public int Calls { get; private set; }

        public Task<KvkPhase> KvkPhaseAsync(int kingdomId, CancellationToken ct) => Hit(Kvk);

        public Task<bool> EventOpenAsync(CancellationToken ct) => Hit(EventOpen);

        public Task<DateTime?> LastGiftPublishedUtcAsync(CancellationToken ct) => Hit(Gift);

        private Task<T> Hit<T>(T value)
        {
            Calls++;
            return Throws is null ? Task.FromResult(value) : Task.FromException<T>(Throws);
        }
    }

    private sealed class Settings(SiteSettings value) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(value);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Clock(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc, TimeSpan.Zero);
    }

    private static SiteMood Mood(Sources sources, SiteSettings? settings = null, IMemoryCache? cache = null) =>
        new(sources, new Settings(settings ?? new SiteSettings { HomeKingdomId = 7 }), cache ?? new MemoryCache(new MemoryCacheOptions()), new Clock(Now), NullLogger<SiteMood>.Instance);

    [Theory]
    [InlineData(KvkPhase.Battle, true, 1, MoodId.Battle)]
    [InlineData(KvkPhase.Battle, false, null, MoodId.Battle)]
    [InlineData(KvkPhase.Prep, true, 1, MoodId.Prep)]
    [InlineData(KvkPhase.None, true, 1, MoodId.Gift)]
    [InlineData(KvkPhase.None, true, 24, MoodId.Gift)] // exactly giftMoodHours old still counts
    [InlineData(KvkPhase.None, false, 24, MoodId.Gift)]
    [InlineData(KvkPhase.None, true, 25, MoodId.Event)] // a stale gift gives way to the open event
    [InlineData(KvkPhase.None, false, 25, MoodId.Calm)]
    [InlineData(KvkPhase.None, true, null, MoodId.Event)]
    [InlineData(KvkPhase.None, false, null, MoodId.Calm)]
    [InlineData(KvkPhase.None, false, -2, MoodId.Gift)] // a publish time a little in the future (clock skew) is fresh
    public void Pick_follows_priority(KvkPhase kvk, bool eventOpen, int? giftAgeHours, MoodId expected)
    {
        DateTime? gift = giftAgeHours is { } h ? Now.AddHours(-h) : null;

        Assert.Equal(expected, SiteMood.Pick(kvk, eventOpen, gift, Now, 24));
    }

    [Fact]
    public void Pick_uses_the_configured_gift_hours()
    {
        Assert.Equal(MoodId.Gift, SiteMood.Pick(KvkPhase.None, false, Now.AddHours(-72), Now, 72));
        Assert.Equal(MoodId.Calm, SiteMood.Pick(KvkPhase.None, false, Now.AddHours(-73), Now, 72));
    }

    [Fact]
    public async Task Mood_without_a_home_kingdom_has_no_kvk()
    {
        var sources = new Sources { Kvk = KvkPhase.Battle, EventOpen = true };

        Assert.Equal(MoodId.Event, await Mood(sources, new SiteSettings()).GetAsync(default));
    }

    [Fact]
    public async Task Mood_falls_back_to_calm_on_error()
    {
        var sources = new Sources { Throws = new InvalidOperationException("db down") };

        Assert.Equal(MoodId.Calm, await Mood(sources).GetAsync(default));
    }

    [Fact]
    public async Task Mood_does_not_swallow_a_cancelled_request()
    {
        var sources = new Sources { Throws = new OperationCanceledException() };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Mood(sources).GetAsync(default));
    }

    [Fact]
    public async Task Mood_is_cached()
    {
        var sources = new Sources { Kvk = KvkPhase.Prep };
        var mood = Mood(sources);

        Assert.Equal(MoodId.Prep, await mood.GetAsync(default));
        var first = sources.Calls;
        sources.Kvk = KvkPhase.Battle;
        Assert.Equal(MoodId.Prep, await mood.GetAsync(default));

        Assert.Equal(first, sources.Calls);
    }

    [Fact]
    public async Task Mood_expires_after_the_configured_seconds()
    {
        var sources = new Sources { Kvk = KvkPhase.Prep };
        var cache = new MemoryCache(new MemoryCacheOptions());
        var mood = Mood(sources, new SiteSettings { HomeKingdomId = 7, MoodCacheSeconds = 10 }, cache);
        await mood.GetAsync(default);

        Assert.True(cache.TryGetValue(SiteMood.CacheKey, out MoodId cached));
        Assert.Equal(MoodId.Prep, cached);
    }

    // An IMightPulseClient that fails the test the moment anything touches it.
    private class Throwing : DispatchProxy
    {
        public int Touched;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Touched++;
            throw new InvalidOperationException("The mood called MightPulse: " + targetMethod?.Name);
        }
    }

    private static async Task SaveAsync(SiteFactory f, MightPulseResource r, object dto)
    {
        var store = f.Services.GetRequiredService<StoredResourceStore>();
        await store.SaveAsync(new StoredCopy(r.Key, JsonSerializer.Serialize(dto, dto.GetType(), MightPulseJson.Options), MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));
    }

    private static SiteFactory SiteWithTouchCounter(out Throwing touch)
    {
        var client = DispatchProxy.Create<IMightPulseClient, Throwing>();
        touch = (Throwing)(object)client;
        return new SiteFactory().ConfigureTestServices(s => s.AddSingleton(client));
    }

    private static KvkScoresDto PrepScores(string status) =>
        new() { Ok = true, Season = 23, Stage = "armament", Days = [new KvkDayScoreDto { Day = 1, Status = status, BeginTs = 1, EndTs = 2 }] };

    [Fact]
    public async Task Never_calls_mightpulse()
    {
        using var f = SiteWithTouchCounter(out var touch);
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = 7 });
        var before = touch.Touched; // background jobs may be what touches it; only the mood's own reads are measured
        var mood = f.Services.GetRequiredService<SiteMood>();

        // Nothing stored: the KvK says nothing, and nothing was fetched to find out.
        Assert.Equal(MoodId.Calm, await mood.GetAsync(default));
        Assert.Equal(before, touch.Touched);

        // A stored prep day in progress is read from the stored copy alone.
        await SaveAsync(f, new KvkScoresResource(7), PrepScores("In Progress"));
        var fresh = f.Services.GetRequiredService<IMoodSources>();
        Assert.Equal(KvkPhase.Prep, await fresh.KvkPhaseAsync(7, default));
        Assert.Equal(before, touch.Touched);
    }

    [Fact]
    public async Task Stored_prep_day_in_progress_is_prep_and_an_ended_one_is_not()
    {
        using var f = SiteWithTouchCounter(out _);
        var sources = f.Services.GetRequiredService<IMoodSources>();
        await SaveAsync(f, new KvkScoresResource(7), PrepScores("Ended"));
        Assert.Equal(KvkPhase.None, await sources.KvkPhaseAsync(7, default));

        await SaveAsync(f, new KvkScoresResource(7), PrepScores("In Progress"));
        Assert.Equal(KvkPhase.Prep, await sources.KvkPhaseAsync(7, default));
        Assert.Equal(KvkPhase.None, await sources.KvkPhaseAsync(8, default));
    }

    // --- The stylesheet and the page ---

    private static string AuroraCss => File.ReadAllText(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app", "05-aurora.css"));

    private static string BuiltCss => File.ReadAllText(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "app.css"));

    private static string WithoutComments(string css) => Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline);

    [Fact]
    public void Aurora_has_reduced_motion_and_still_rules()
    {
        var css = WithoutComments(AuroraCss);

        var reduced = Regex.Match(css, @"@media \(prefers-reduced-motion: reduce\)\s*\{(?<body>.*?\.k-aurora-blob\s*\{[^}]*\})", RegexOptions.Singleline);
        Assert.True(reduced.Success, "no reduced-motion rule for the aurora");
        Assert.Contains("animation: none", reduced.Groups["body"].Value);
        Assert.Matches(@"\[data-aurora=""still""\]\s+\.k-aurora-blob\s*\{[^}]*animation:\s*none", css);
        Assert.Contains("[data-mood=\"battle\"]", css);
        Assert.Contains("[data-mood=\"gift\"]", css);
        Assert.Contains("--k-aurora-1", css);
        // The bundle carries it too.
        Assert.Contains("k-aurora-blob", BuiltCss);
    }

    [Fact]
    public void Animated_layer_uses_transform_only()
    {
        var css = WithoutComments(AuroraCss);

        var keyframes = Regex.Matches(css, @"@keyframes\s+(?<name>k-aurora[\w-]*)\s*\{(?<body>(?:[^{}]*\{[^{}]*\})+)\s*\}");
        Assert.True(keyframes.Count >= 3, "expected the aurora keyframes");
        foreach (Match k in keyframes)
        {
            var props = Regex.Matches(k.Groups["body"].Value, @"([\w-]+)\s*:").Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.Equal(["transform"], props);
        }
        // A blurred layer is a repaint every frame on a low-end phone: the glows are gradients that fade by themselves.
        Assert.DoesNotContain("filter", css);
        Assert.DoesNotContain("backdrop-filter", css);
        Assert.DoesNotContain("blur(", css);
    }

    [Fact]
    public async Task Layout_renders_mood()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();

        Assert.Contains("data-mood=\"calm\"", html);
        Assert.Matches(@"<div class=""k-aurora"" aria-hidden=""true"">(\s*<i class=""k-aurora-blob k-aurora-blob--[123]""></i>){3}\s*</div>", html);
        // The script comes only in the shell's "scripts" slot (Task 1.3 renders it); the markup slot carries none.
        Assert.DoesNotContain("aurora.js", html);
    }

    [Fact]
    public void Hook_loads_aurora_script_only_in_the_scripts_slot()
    {
        var hook = File.ReadAllText(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "Views", "Shared", "K", "_LayoutHookAurora.cshtml"));

        Assert.Matches(@"if \(scriptsSlot\)\s*\{[^}]*src=""~/js/k/aurora\.js""", hook);
        Assert.Contains("@model object?", hook);
    }

    [Fact]
    public async Task Layout_shows_the_stored_prep_mood()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = 7 });
        await SaveAsync(f, new KvkScoresResource(7), PrepScores("In Progress"));
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();

        Assert.Contains("data-mood=\"prep\"", html);
    }
}
