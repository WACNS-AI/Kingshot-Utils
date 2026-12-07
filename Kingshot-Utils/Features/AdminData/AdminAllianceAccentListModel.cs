using Kingshot_Utils.Features.AllianceAccents;
using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.AdminData;

/// <summary>The alliance colours list: one page of coloured alliances and the "Open" form (what was typed, and whether it named an unknown alliance).</summary>
public sealed record AdminAllianceAccentListModel(Paged<AllianceAccentRow> Rows, string? Kingdom, string? Tag, bool Unknown, bool Invalid);
