using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Events;

/// <summary>
/// Batch 5 removes the event CSS that no page uses any more. These checks pin the removed selectors and keep the
/// batch-5 block in site.css delimited by exactly one start and one end marker.
/// </summary>
public class EventCssCleanupTests
{
    private const string BatchStart = "/* ==== kc batch 5: events ==== */";
    private const string BatchEnd = "/* ==== end kc batch 5 ==== */";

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

        Assert.Equal(1, Regex.Matches(css, Regex.Escape(BatchStart)).Count);
        Assert.Equal(1, Regex.Matches(css, Regex.Escape(BatchEnd)).Count);
        Assert.True(
            css.IndexOf(BatchStart, StringComparison.Ordinal) < css.IndexOf(BatchEnd, StringComparison.Ordinal),
            "the batch-5 start marker must come before its end marker"
        );
    }
}
