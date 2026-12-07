using Kingshot_Utils.Localization.Audit;

namespace Kingshot_Utils.Features.AdminSite;

/// <param name="Detail">The problems of the chosen cell (source and culture), narrowed by <paramref name="Problem"/>; at most <see cref="AdminLanguagesPageModel.DetailLimit"/> rows.</param>
public sealed record AdminLanguagesPageModel(
    AuditResult Result,
    string? Source,
    string? Culture,
    string? Problem,
    IReadOnlyList<MissingText> Detail,
    int DetailTotal,
    string? Done
)
{
    /// <summary>The detail list stops here; the CSV carries everything.</summary>
    public const int DetailLimit = 300;

    public bool Truncated => DetailTotal > Detail.Count;
}
