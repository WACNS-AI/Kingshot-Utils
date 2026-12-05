namespace Kingshot_Utils.Features.Mood;

/// <summary>
/// What the site feels like right now; it tints the aurora behind every page (<c>data-mood</c> on <c>&lt;html&gt;</c>). Listed from
/// the quietest to the loudest-but-one; the order here is not the priority (see <see cref="SiteMood.Pick"/>).
/// </summary>
public enum MoodId
{
    Calm,
    Event,
    Gift,
    Prep,
    Battle,
}

public static class MoodIds
{
    /// <summary>The value of <c>data-mood</c>: the lower-case name.</summary>
    public static string ToAttr(this MoodId mood) =>
        mood switch
        {
            MoodId.Event => "event",
            MoodId.Gift => "gift",
            MoodId.Prep => "prep",
            MoodId.Battle => "battle",
            _ => "calm",
        };
}
