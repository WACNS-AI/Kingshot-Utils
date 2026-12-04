using Kingshot_Utils.Paging;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>
/// The admin search boxes match <c>%</c> and <c>_</c> as the characters typed, never as SQL wildcards.
/// </summary>
public class LikeEscapingTests
{
    [Fact]
    public void Escape_backslashes_percent_and_underscore()
    {
        Assert.Equal(@"a\_b\%c\\d", SqlLike.Escape(@"a_b%c\d"));
        Assert.Equal("plain", SqlLike.Escape("plain"));
    }

    [Fact]
    public async Task Audit_action_and_actor_filters_match_wildcards_literally()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        foreach (var (actor, action) in new[] { ("a_b", "like_test.one"), ("axb", "likextest.two"), ("100%", "like%test.three") })
            await db.ExecuteAsync(
                "INSERT INTO audit_log (utc, actor_name, action) VALUES (@now, @actor, @action)",
                new
                {
                    now = DateTime.UtcNow,
                    actor,
                    action,
                }
            );
        var log = f.Services.GetRequiredService<AuditLog>();

        async Task<string[]> Actors(AuditQuery q) =>
            (await log.SearchAsync(q, KeysetRequest.FirstPage(50))).Rows.Select(r => r.ActorName ?? "").Where(n => n is "a_b" or "axb" or "100%").Order().ToArray();

        Assert.Equal(["a_b"], await Actors(new AuditQuery(Actor: "a_b")));
        Assert.Equal(["a_b"], await Actors(new AuditQuery(Actor: "_")));
        Assert.Equal(["100%"], await Actors(new AuditQuery(Actor: "%")));
        Assert.Equal(["a_b"], await Actors(new AuditQuery(Action: "like_")));
        Assert.Equal(["100%"], await Actors(new AuditQuery(Action: "like%")));
        Assert.Empty(await Actors(new AuditQuery(Action: "%test")));
    }

    [Fact]
    public async Task Traffic_path_filter_matches_wildcards_literally()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        foreach (var path in new[] { "/like-test/50%off", "/like-test/50xoff", "/like-test/a_b", "/like-test/axb" })
            await db.ExecuteAsync(
                "INSERT INTO request_log (utc, method, path, status, duration_ms, device) VALUES (@now, 'GET', @path, 200, 1, 'desktop')",
                new { now = DateTime.UtcNow, path }
            );
        var stats = f.Services.GetRequiredService<TrafficStats>();

        async Task<string[]> Paths(string filter) =>
            (
                await stats.RowsAsync(
                    new TrafficQuery(DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1), Path: filter, IncludeStatic: true)
                )
            )
                .Rows.Select(r => r.Path)
                .Order()
                .ToArray();

        Assert.Equal(["/like-test/50%off"], await Paths("%"));
        Assert.Equal(["/like-test/a_b"], await Paths("_"));
        Assert.Equal(["/like-test/a_b"], await Paths("a_b"));
        Assert.Equal(["/like-test/50%off", "/like-test/50xoff", "/like-test/a_b", "/like-test/axb"], await Paths("/like-test/"));
    }

    [Fact]
    public async Task Error_log_trace_prefix_and_text_match_wildcards_literally()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        foreach (var (trace, message) in new[] { ("ab" + new string('0', 30), "100% done"), ("cd" + new string('0', 30), "1000 done") })
            await db.ExecuteAsync(
                "INSERT INTO error_log (utc, trace_id, source, exception_type, message, detail) VALUES (@now, @trace, 'test', 'Test', @message, '')",
                new
                {
                    now = DateTime.UtcNow,
                    trace,
                    message,
                }
            );
        var log = f.Services.GetRequiredService<ErrorLog>();

        async Task<string[]> Messages(string? prefix, string? text) =>
            (await log.SearchAsync(prefix, text, KeysetRequest.FirstPage(50), CancellationToken.None))
                .Rows.Select(r => r.Message)
                .Where(m => m is "100% done" or "1000 done")
                .Order()
                .ToArray();

        Assert.Equal(["100% done"], await Messages("AB", null));
        Assert.Empty(await Messages("_", null));
        Assert.Empty(await Messages("%", null));
        Assert.Equal(["100% done"], await Messages(null, "100%"));
        Assert.Equal(["100% done", "1000 done"], await Messages(null, "100"));
    }
}
