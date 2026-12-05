using System.Text.RegularExpressions;

namespace Kingshot_Utils.Tests.Events;

/// <summary>
/// The old event CSS that no page uses any more stays out of app.css.
/// </summary>
public class EventCssCleanupTests
{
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
        var css = File.ReadAllText(Path.Combine(RepoRoot(), "Kingshot-Utils", "wwwroot", "css", "app.css"));

        var leftover = DeletedSelectors.Where(name => Regex.IsMatch(css, $@"\.{Regex.Escape(name)}(?![\w-])")).ToList();
        Assert.True(leftover.Count == 0, "still in app.css: " + string.Join(", ", leftover));
    }
}
