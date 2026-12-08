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
using Microsoft.Extensions.Logging;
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
        public Task? Gate { get; set; }
        public int Calls;
        public IReadOnlyList<string> LastStages { get; private set; } = [];
        public string? StageSeen { get; set; }

        public async Task<KvkPhase> KvkPhaseAsync(int kingdomId, IReadOnlyList<string> battleStages, CancellationToken ct)
        {
            LastStages = battleStages;
            if (StageSeen is { } stage && battleStages.Contains(stage.Trim(), StringComparer.OrdinalIgnoreCase))
                return KvkPhase.Battle;
            return await Hit(Kvk);
        }

        public Task<bool> EventOpenAsync(CancellationToken ct) => Hit(EventOpen);

        public Task<DateTime?> LastGiftPublishedUtcAsync(CancellationToken ct) => Hit(Gift);

        private async Task<T> Hit<T>(T value)
        {
            Interlocked.Increment(ref Calls);
            if (Gate is not null)
                await Gate;
            return Throws is null ? value : throw Throws;
        }
    }

    private sealed class Settings(SiteSettings value) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(value);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Clock(DateTime utc) : TimeProvider
    {
        private DateTimeOffset _now = new(utc, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class CountingLog : ILogger<SiteMood>
    {
        public int Warnings;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                Interlocked.Increment(ref Warnings);
        }
    }

    private static SiteMood Mood(Sources sources, SiteSettings? settings = null, Clock? clock = null, ILogger<SiteMood>? log = null) =>
        new(sources, new Settings(settings ?? new SiteSettings { HomeKingdomId = 7 }), clock ?? new Clock(Now), log ?? NullLogger<SiteMood>.Instance);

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
    public async Task Persistent_failure_costs_one_lookup_and_one_warning_per_interval()
    {
        var sources = new Sources { Throws = new InvalidOperationException("db down") };
        var log = new CountingLog();
        var clock = new Clock(Now);
        var mood = Mood(sources, new SiteSettings { HomeKingdomId = 7, MoodCacheSeconds = 600 }, clock, log);

        for (var i = 0; i < 50; i++)
            Assert.Equal(MoodId.Calm, await mood.GetAsync(default));
        var calls = sources.Calls;
        Assert.Equal(1, log.Warnings);

        // The failure is remembered for at most FailureSeconds (not the 600 s of a good answer), then tried once more.
        clock.Advance(TimeSpan.FromSeconds(SiteMood.FailureSeconds + 1));
        for (var i = 0; i < 50; i++)
            await mood.GetAsync(default);
        Assert.Equal(2, log.Warnings);
        Assert.True(sources.Calls > calls);
    }

    [Fact]
    public async Task Concurrent_requests_share_one_computation_and_a_cancelled_one_does_not_fail_the_others()
    {
        var gate = new TaskCompletionSource();
        var sources = new Sources { Kvk = KvkPhase.Prep, Gate = gate.Task };
        var mood = Mood(sources);
        using var cancelFirst = new CancellationTokenSource();

        var first = mood.GetAsync(cancelFirst.Token);
        var others = Enumerable.Range(0, 20).Select(_ => mood.GetAsync(default)).ToArray();
        cancelFirst.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        gate.SetResult();

        Assert.All(await Task.WhenAll(others), m => Assert.Equal(MoodId.Prep, m));
        Assert.Equal(1, sources.Calls); // prep is decided by the KvK alone: one source call for all 21 requests
        Assert.Equal(MoodId.Prep, await mood.GetAsync(default));
        Assert.Equal(1, sources.Calls);
    }

    [Fact]
    public async Task Mood_does_not_stop_when_the_first_caller_is_already_cancelled()
    {
        // The source waits on a gate, so the computation is still running when the cancelled caller asks: without it the
        // computation could finish first and hand the cancelled caller the answer, which made this test flaky.
        var gate = new TaskCompletionSource();
        var sources = new Sources { Kvk = KvkPhase.Prep, Gate = gate.Task };
        var mood = Mood(sources);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mood.GetAsync(cancelled.Token));
        gate.SetResult();
        // The shared computation went on without it and its answer is there for the next request.
        Assert.Equal(MoodId.Prep, await mood.GetAsync(default));
        Assert.Equal(1, sources.Calls);
    }

    [Fact]
    public async Task Mood_is_reused_until_the_configured_seconds_have_passed()
    {
        var sources = new Sources { Kvk = KvkPhase.Prep };
        var clock = new Clock(Now);
        var mood = Mood(sources, new SiteSettings { HomeKingdomId = 7, MoodCacheSeconds = 60 }, clock);

        Assert.Equal(MoodId.Prep, await mood.GetAsync(default));
        sources.Kvk = KvkPhase.None;
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(MoodId.Prep, await mood.GetAsync(default)); // still the first answer

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(MoodId.Calm, await mood.GetAsync(default)); // worked out again
    }

    [Fact]
    public async Task A_configured_battle_stage_gives_battle_whatever_its_letter_case()
    {
        var sources = new Sources { Kvk = KvkPhase.Prep, StageSeen = " Showdown " };

        Assert.Equal(MoodId.Prep, await Mood(sources, new SiteSettings { HomeKingdomId = 7 }).GetAsync(default));
        var configured = new SiteSettings { HomeKingdomId = 7, KvkBattleStages = ["showdown", " Other "] };
        Assert.Equal(MoodId.Battle, await Mood(sources, configured).GetAsync(default));
        Assert.Equal(["showdown", "other"], sources.LastStages);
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
        Assert.Equal(KvkPhase.Prep, await fresh.KvkPhaseAsync(7, [], default));
        Assert.Equal(before, touch.Touched);
    }

    [Fact]
    public async Task Stored_prep_day_in_progress_is_prep_and_an_ended_one_is_not()
    {
        using var f = SiteWithTouchCounter(out _);
        var sources = f.Services.GetRequiredService<IMoodSources>();
        await SaveAsync(f, new KvkScoresResource(7), PrepScores("Ended"));
        Assert.Equal(KvkPhase.None, await sources.KvkPhaseAsync(7, [], default));

        await SaveAsync(f, new KvkScoresResource(7), PrepScores("In Progress"));
        Assert.Equal(KvkPhase.Prep, await sources.KvkPhaseAsync(7, [], default));
        Assert.Equal(KvkPhase.None, await sources.KvkPhaseAsync(8, [], default));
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
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddShellProbes());
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/__test/k/app-shell")).Content.ReadAsStringAsync();

        Assert.Contains("data-mood=\"calm\"", html);
        Assert.Matches(@"<div class=""k-aurora"" aria-hidden=""true"">(\s*<i class=""k-aurora-blob k-aurora-blob--[123]""></i>){3}\s*</div>", html);
        // The script comes only in the shell's "scripts" slot, as one module tag; the markup slot carries none.
        Assert.Single(Regex.Matches(html, "aurora[.]js"));
        Assert.Contains("<script type=\"module\" src=\"/js/k/aurora.js?v=", html);
    }

    [Fact]
    public async Task Stored_stage_in_the_configured_battle_stages_is_battle()
    {
        using var f = SiteWithTouchCounter(out _);
        var sources = f.Services.GetRequiredService<IMoodSources>();
        await SaveAsync(f, new KvkResource(7), new KvkDto { Ok = true, Season = 23, Stage = "Showdown" });

        Assert.Equal(KvkPhase.None, await sources.KvkPhaseAsync(7, ["armament"], default));
        Assert.Equal(KvkPhase.Battle, await sources.KvkPhaseAsync(7, ["showdown"], default));
    }

    [Fact]
    public void Text_stays_readable_over_the_strongest_battle_glow_in_night()
    {
        var themes = File.ReadAllText(Path.Combine(Features.SiteCssTests.RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "v2", "app", "02-themes.css"));
        var night = themes[themes.IndexOf("[data-theme=\"night\"]", StringComparison.Ordinal)..];
        night = night[..night.IndexOf('}')];
        string Token(string name) => Regex.Match(night, Regex.Escape(name) + @":\s*([^;]+);").Groups[1].Value.Trim();

        // Battle mixes each aurora colour toward the loss colour, so the brightest ingredient, taken at full strength (glows
        // overlapping), is a bound for any point of the layer.
        var glows = new[] { "--k-aurora-1", "--k-aurora-2", "--k-aurora-3", "--k-loss" }.Select(Token).ToList();
        var glass = Token("--k-surface-glass");
        var text = Token("--k-text");
        foreach (var glow in glows)
            Assert.True(ContrastMath.Ratio(text, glass, glow) >= 4.5, $"text on glass over {glow}");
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
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddShellProbes());
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = 7 });
        await SaveAsync(f, new KvkScoresResource(7), PrepScores("In Progress"));
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/__test/k/app-shell")).Content.ReadAsStringAsync();

        Assert.Contains("data-mood=\"prep\"", html);
    }
}
