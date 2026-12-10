namespace Kingshot_Utils.Features.Intel.Changes;

/// <summary>
/// The model of <c>Intel/_ChangeRow</c>, one row of a change feed (spec S4 §4.1). <see cref="Text"/> is the finished sentence (names and numbers
/// already in direction isolates), <see cref="Icon"/> and <see cref="Tone"/> pick the tile, <see cref="Day"/> is the "as of" day.
/// The target-alert rows of S4-k add their own constructor on top of this record; the markup is shared.
/// </summary>
public sealed record ChangeRowVm(string Anchor, string Text, string Icon, string Tone, DateOnly Day, bool ShowDay);
