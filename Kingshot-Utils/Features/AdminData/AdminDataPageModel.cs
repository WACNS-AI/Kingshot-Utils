using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminData;

public sealed record AdminDataPageModel(
    StoredSummary Stats,
    string? Done,
    string? Error,
    IReadOnlyList<(string Key, string Outcome)> HomeResults,
    bool HasHome,
    Kingshot_Utils.Features.Images.ImageStats Images,
    string ImageHosts,
    int ImageMaxKilobytes,
    int ImageRefreshDays
);
