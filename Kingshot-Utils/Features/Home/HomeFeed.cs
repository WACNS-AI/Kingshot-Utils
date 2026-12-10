namespace Kingshot_Utils.Features.Home;

/// <summary>What a feed row is about: a new gift code, a watched player or alliance whose power moved, or the quiet list.</summary>
/// <remarks>The order is the tie-break order for rows dated the same day.</remarks>
public enum FeedKind
{
    GiftCode,
    Watch,
    Quiet,
}

/// <summary>The colour family of a feed row's icon: gift code = win, watch = ember, quiet = info.</summary>
public enum FeedTone
{
    Win,
    Ember,
    Info,
}

/// <summary>
/// One row of Home's Kingdom watch. <see cref="TitleKey"/> is a plural base key where a count drives the wording;
/// <see cref="WhenUtc"/> is null when the row has no date (it sorts last).
/// </summary>
public sealed record FeedItemVm(
    FeedKind Kind,
    FeedTone Tone,
    string TitleKey,
    IReadOnlyList<string> TitleArgs,
    string Href,
    DateTime? WhenUtc,
    string SourceKey
);

/// <summary>How old a feed row is, as a localisable key and number, for "5 minutes ago" style labels.</summary>
public static class FeedAge
{
    /// <summary>The key and count for an age: now under a minute, then minutes, hours and days. A negative age counts as now.</summary>
    public static (string Key, int N) For(TimeSpan age)
    {
        if (age < TimeSpan.FromMinutes(1))
            return ("HomeKc.Age.Now", 0);
        if (age < TimeSpan.FromMinutes(60))
            return ("HomeKc.Age.Minutes", (int)age.TotalMinutes);
        if (age < TimeSpan.FromHours(48))
            return ("HomeKc.Age.Hours", (int)age.TotalHours);
        return ("HomeKc.Age.Days", (int)age.TotalDays);
    }
}
