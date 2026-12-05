using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Events;

/// <summary>
/// Batch 5 removes the event CSS that no page uses any more. These checks pin the removed selectors and confirm the
/// old events source file (wwwroot/css/src/20-kc-events.css) is gone from the build.
/// </summary>
public class EventCssCleanupTests
{
    private const string EventsSource = "20-kc-events.css";

    private static readonly string[] DeletedSelectors =
    {
        "game-calendar",
        "calendar-reset",
        "calendar-countdown",
        "event-list",
        "event-item",
        "event-name",
        "event-when",
        "signup-next-list",
        "signup-note",
        "signup-mine",
        "signup-share",
    };

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void No_unused_event_classes_remain()
    {
        var css = File.ReadAllText(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "site.css"));

        var leftover = DeletedSelectors.Where(name => Regex.IsMatch(css, $@"\.{Regex.Escape(name)}(?![\w-])")).ToList();
        Assert.True(leftover.Count == 0, "still in site.css: " + string.Join(", ", leftover));

        var cssDir = Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "src");
        var order = File.ReadAllLines(Path.Combine(cssDir, "_order.txt")).Select(l => l.Trim());
        // The v2 event pages carry their own styles, so the old events source file is gone entirely.
        Assert.DoesNotContain(EventsSource, order);
        Assert.False(File.Exists(Path.Combine(cssDir, EventsSource)), "the old events source file is back");
    }
}
