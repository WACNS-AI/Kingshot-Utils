using Kingshot_Utils.Features.LowData;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Http;
using LowDataService = Kingshot_Utils.Features.LowData.LowData;

namespace Kingshot_Utils.Tests.LowData;

/// <summary>Who gets low-data mode: the switch, the visitor's cookie, the admin's default, then the device's Save-Data header.</summary>
public sealed class LowDataResolverTests
{
    /// <summary>The catalog values a test sets; anything not set is the setting's default.</summary>
    internal sealed class StubSettings(Dictionary<string, object>? values = null) : ISettings
    {
        private readonly Dictionary<string, object> _values = values ?? [];

        public Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default) => Task.FromResult(Current(key));

        public T Current<T>(SettingKey<T> key)
        {
            if (_values.TryGetValue(key.Key, out var v))
                return (T)v;
            var def = LowDataSettings.Definitions.Single(d => d.Key == key.Key);
            return (T)def.Default;
        }

        public Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task ResetAsync(string key, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static DefaultHttpContext Request(string? saveData = null, string? cookie = null)
    {
        var ctx = new DefaultHttpContext();
        if (saveData is not null)
            ctx.Request.Headers["Save-Data"] = saveData;
        if (cookie is not null)
            ctx.Request.Headers.Cookie = $"{LowDataCookie.Name}={cookie}";
        return ctx;
    }

    private static LowDataService Resolver(params (string Key, object Value)[] set) =>
        new(new StubSettings(set.ToDictionary(s => s.Key, s => s.Value)));

    private static bool Varies(HttpContext ctx) => ctx.Response.Headers.Vary.ToString().Contains("Save-Data", StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Nothing_set_is_off()
    {
        var ctx = Request();
        Assert.False(Resolver().IsOn(ctx));
    }

    [Theory]
    [InlineData("on", true)]
    [InlineData(" ON ", true)]
    [InlineData("off", false)]
    [InlineData("yes", false)]
    public void The_header_alone_turns_it_on_only_when_it_says_on(string header, bool expected)
    {
        Assert.Equal(expected, Resolver().IsOn(Request(saveData: header)));
    }

    [Fact]
    public void The_cookie_beats_the_header_in_both_directions()
    {
        Assert.False(Resolver().IsOn(Request(saveData: "on", cookie: "off")));
        Assert.True(Resolver().IsOn(Request(cookie: "on")));
    }

    [Fact]
    public void A_garbage_or_auto_cookie_is_ignored()
    {
        Assert.True(Resolver().IsOn(Request(saveData: "on", cookie: "maybe")));
        Assert.False(Resolver().IsOn(Request(cookie: "maybe")));
        Assert.True(Resolver().IsOn(Request(saveData: "on", cookie: "auto")));
    }

    [Fact]
    public void The_admin_default_applies_when_the_visitor_has_not_chosen()
    {
        Assert.True(Resolver((LowDataSettings.DefaultMode.Key, "on")).IsOn(Request()));
        Assert.False(Resolver((LowDataSettings.DefaultMode.Key, "off")).IsOn(Request(saveData: "on")));
        // The visitor's own choice still wins over the default.
        Assert.False(Resolver((LowDataSettings.DefaultMode.Key, "on")).IsOn(Request(cookie: "off")));
        Assert.True(Resolver((LowDataSettings.DefaultMode.Key, "off")).IsOn(Request(cookie: "on")));
    }

    [Fact]
    public void The_master_switch_turns_everything_off()
    {
        var low = Resolver((LowDataSettings.Enabled.Key, false));
        Assert.False(low.IsOn(Request(saveData: "on", cookie: "on")));
        Assert.False(low.CutImages(Request(cookie: "on")));
        Assert.Equal(1, low.PollMultiplier(Request(cookie: "on")));
    }

    [Fact]
    public void Each_cut_is_its_own_switch_and_polling_follows_the_multiplier()
    {
        var ctx = Request(cookie: "on");
        var all = Resolver();
        Assert.True(all.CutImages(ctx));
        Assert.True(all.CutFonts(ctx));
        Assert.True(all.CutMotion(ctx));
        Assert.True(all.PauseHiddenPolling(ctx));
        Assert.Equal(3, all.PollMultiplier(ctx));

        var some = Resolver(
            (LowDataSettings.CutImages.Key, false),
            (LowDataSettings.CutFonts.Key, false),
            (LowDataSettings.CutMotion.Key, false),
            (LowDataSettings.PauseHiddenPolling.Key, false),
            (LowDataSettings.PollMultiplier.Key, 5)
        );
        var ctx2 = Request(cookie: "on");
        Assert.True(some.IsOn(ctx2));
        Assert.False(some.CutImages(ctx2));
        Assert.False(some.CutFonts(ctx2));
        Assert.False(some.CutMotion(ctx2));
        Assert.False(some.PauseHiddenPolling(ctx2));
        Assert.Equal(5, some.PollMultiplier(ctx2));
    }

    [Fact]
    public void Off_means_a_multiplier_of_one()
    {
        Assert.Equal(1, Resolver().PollMultiplier(Request()));
    }

    [Fact]
    public void The_answer_is_worked_out_once_per_request()
    {
        var ctx = Request(saveData: "on");
        var low = Resolver();
        var first = low.State(ctx);

        ctx.Request.Headers.Remove("Save-Data"); // a later change in the request does not change the answer
        Assert.Same(first, low.State(ctx));
        Assert.Equal(1, ctx.Response.Headers.Vary.Count);
    }

    [Fact]
    public void Vary_is_sent_whenever_the_header_decides_and_not_when_the_cookie_or_default_does()
    {
        var withHeader = Request(saveData: "on");
        Resolver().IsOn(withHeader);
        Assert.True(Varies(withHeader));

        var withoutHeader = Request();
        Resolver().IsOn(withoutHeader);
        Assert.True(Varies(withoutHeader)); // a cache must not serve this copy to a device that does send it

        var cookie = Request(saveData: "on", cookie: "off");
        Resolver().IsOn(cookie);
        Assert.False(Varies(cookie));

        var byDefault = Request(saveData: "on");
        Resolver((LowDataSettings.DefaultMode.Key, "on")).IsOn(byDefault);
        Assert.False(Varies(byDefault));
    }

    [Fact]
    public void The_cookie_is_http_only_and_lasts_a_year()
    {
        var opts = LowDataCookie.Options(new DefaultHttpContext().Request);
        Assert.True(opts.HttpOnly);
        Assert.Equal("/", opts.Path);
        Assert.True(opts.Expires > DateTimeOffset.UtcNow.AddDays(360));
    }
}
