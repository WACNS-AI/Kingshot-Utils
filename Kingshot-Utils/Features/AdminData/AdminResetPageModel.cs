using Kingshot_Utils.Data.Reset;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Search;

namespace Kingshot_Utils.Features.AdminData;

public sealed record AdminResetPageModel(
    IReadOnlyList<ResetGroupRow> Groups,
    IReadOnlyList<string> Kept,
    DataResetStatus Status,
    bool RebuildRunning,
    string? Done
);
