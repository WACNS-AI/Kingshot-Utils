using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Changelog;

namespace Kingshot_Utils.Tests.Changelog;

/// <summary>The changelog's pure rules: body text, the seen cookie, the dot rules and the link check. No server.</summary>
public class ChangelogRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Body_text_has_paragraphs_and_bullets_and_nothing_else()
    {
        var blocks = ChangelogText.Blocks("First line\ncontinues here\n\n- one\n- two\nthen text\n\n<script>x</script>");

        Assert.Equal(4, blocks.Count);
        Assert.False(blocks[0].IsList);
        Assert.Equal("First line continues here", blocks[0].Lines[0]);
        Assert.True(blocks[1].IsList);
        Assert.Equal(["one", "two"], blocks[1].Lines);
        Assert.Equal("then text", blocks[2].Lines[0]);
        Assert.Equal("<script>x</script>", blocks[3].Lines[0]); // kept as text; the view encodes it
        Assert.Empty(ChangelogText.Blocks("  \n "));
        Assert.Empty(ChangelogText.Blocks(null));
    }

    [Theory]
    [InlineData("/intel", true)]
    [InlineData("/", true)]
    [InlineData("/kvk/matchups?x=1#a", true)]
    [InlineData("//evil.example", false)]
    [InlineData("/\evil.example", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("intel", false)]
    [InlineData("", false)]
    [InlineData("/has space", false)]
    [InlineData("/line\nbreak", false)]
    public void Only_an_internal_path_is_a_valid_link(string href, bool valid) => Assert.Equal(valid, ChangelogService.IsInternalPath(href));

    [Fact]
    public void A_link_over_200_characters_is_refused() => Assert.False(ChangelogService.IsInternalPath("/" + new string('a', 200)));

    [Fact]
    public void The_cookie_round_trips_and_rounds_up_to_the_minute()
    {
        var at = new DateTime(2026, 12, 10, 12, 0, 30, DateTimeKind.Utc);
        var value = SeenCookie.Write(new Dictionary<string, DateTime> { ["scout.search"] = at });

        var back = SeenCookie.Parse(value);

        Assert.Equal(new DateTime(2026, 12, 10, 12, 1, 0, DateTimeKind.Utc), back["scout.search"]);
        Assert.True(back["scout.search"] >= at, "a visit is never older than an entry published a moment before it");
    }

    [Fact]
    public void The_cookie_keeps_at_most_20_keys_and_600_bytes_dropping_the_oldest()
    {
        var many = Enumerable.Range(0, 40).ToDictionary(i => "item.key-number-" + i, i => Now.AddMinutes(i));
        var value = SeenCookie.Write(many);

        Assert.True(System.Text.Encoding.UTF8.GetByteCount(value) <= SeenCookie.MaxBytes);
        var parsed = SeenCookie.Parse(value);
        Assert.True(parsed.Count <= SeenCookie.MaxKeys);
        Assert.Contains("item.key-number-39", parsed.Keys); // the newest survives
        Assert.DoesNotContain("item.key-number-0", parsed.Keys); // the oldest does not
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData(";;;:::")]
    [InlineData("a:b;c:")]
    [InlineData("bad key!:5")]
    [InlineData("scout.search:99999999999999999999")]
    public void A_cookie_that_does_not_parse_is_empty_and_never_throws(string value) => Assert.Empty(SeenCookie.Parse(value));

    private static NavDotSet Dots(IEnumerable<DotEntry> entries, Func<string, DateTime?>? seen = null, int days = 14, string[]? visible = null, bool link = true) =>
        DotRules.Compute(entries, Now, days, seen ?? (_ => null), (visible ?? ["scout.search", "home.schedule"]).ToHashSet(), link);

    [Fact]
    public void An_unseen_entry_in_the_window_dots_its_item_and_the_link()
    {
        var dots = Dots([new DotEntry(1, "scout.search", Now.AddDays(-1))]);

        Assert.True(dots.Has("scout.search"));
        Assert.False(dots.Has("home.schedule"));
        Assert.True(dots.Changelog);
    }

    [Fact]
    public void A_tab_has_a_dot_when_any_of_its_items_does()
    {
        var dots = Dots([new DotEntry(1, "scout.compare", Now.AddHours(-1))], visible: ["scout.compare"]);
        var tab = SiteNavigation.All.Single(t => t.Id == SiteNavigation.ScoutTab);

        Assert.True(dots.HasTab(tab));
        Assert.False(dots.HasTab(SiteNavigation.All.Single(t => t.Id == SiteNavigation.KvkTab)));
    }

    [Fact]
    public void The_window_is_dot_days_and_zero_turns_dots_off()
    {
        var old = new DotEntry(1, "scout.search", Now.AddDays(-15));
        var edge = new DotEntry(2, "home.schedule", Now.AddDays(-14));

        Assert.False(Dots([old]).Has("scout.search"));
        Assert.True(Dots([edge]).Has("home.schedule"));
        Assert.True(Dots([old], days: 20).Changelog); // 15 days is inside a 20 day window
        Assert.False(Dots([edge], days: 0).Any);
    }

    [Fact]
    public void A_future_entry_has_no_dot_yet()
    {
        Assert.False(Dots([new DotEntry(1, "scout.search", Now.AddMinutes(5))]).Any);
    }

    [Fact]
    public void Seen_clears_only_entries_published_before_it()
    {
        var entry = new DotEntry(1, "scout.search", Now.AddHours(-2));

        var seenAfter = Dots([entry], key => key == "scout.search" ? Now.AddHours(-1) : null);
        Assert.False(seenAfter.Has("scout.search"));
        Assert.True(seenAfter.Changelog); // the link has its own mark

        var seenBefore = Dots([entry], key => key == "scout.search" ? Now.AddHours(-3) : null);
        Assert.True(seenBefore.Has("scout.search"));

        var linkSeen = Dots([entry], key => key == NavDots.ChangelogKey ? Now.AddHours(-1) : null);
        Assert.False(linkSeen.Changelog);
        Assert.True(linkSeen.Has("scout.search"));
    }

    [Fact]
    public void An_item_that_is_not_drawn_gets_no_dot_and_a_hidden_link_gets_none()
    {
        var dots = Dots([new DotEntry(1, "kvk.pairings", Now.AddHours(-1))], link: false);

        Assert.False(dots.Has("kvk.pairings"));
        Assert.False(dots.Changelog);
        Assert.False(dots.Any);
    }

    [Fact]
    public void An_entry_without_an_item_only_marks_the_link()
    {
        var dots = Dots([new DotEntry(1, null, Now.AddHours(-1))]);

        Assert.Empty(dots.Items);
        Assert.True(dots.Changelog);
    }
}
