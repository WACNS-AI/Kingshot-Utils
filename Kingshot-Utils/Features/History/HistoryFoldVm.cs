namespace Kingshot_Utils.Features.History;

/// <summary>
/// What the <c>_HistoryFold</c> partial needs: whether the fold is open (the history query runs only then) and the
/// arguments of the History view component (Kind is "player", "alliance" or "kingdom").
/// </summary>
public sealed record HistoryFoldVm(
    bool Open,
    string Kind,
    long? GovernorId = null,
    long? Uid = null,
    int? Kid = null,
    string? Tag = null,
    long? Aid = null
);
