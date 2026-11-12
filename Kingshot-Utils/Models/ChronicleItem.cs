namespace Kingshot_Utils.Models;

public enum ChronicleKind
{
    Info,
    Loss,
    Win,
    Join,
    Milestone,
}

/// <summary>
/// One entry in the chronicle band under the header. A controller sets
/// <c>ViewData[ChronicleItem.ViewDataKey]</c> to an <see cref="IReadOnlyList{ChronicleItem}"/>; null or empty hides the band.
/// <paramref name="Text"/> is shown with dir="auto" because it usually carries game names.
/// </summary>
public sealed record ChronicleItem(
    string Text,
    ChronicleKind Kind = ChronicleKind.Info,
    string? Href = null,
    DateTime? WhenUtc = null,
    bool IsNew = false)
{
    public const string ViewDataKey = "ChronicleItems";
}
