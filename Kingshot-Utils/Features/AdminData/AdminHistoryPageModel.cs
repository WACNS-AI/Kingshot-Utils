using Kingshot_Utils.Features.History;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminData;

public sealed record AdminHistoryPageModel(HistoryCounts Counts, DateOnly? LastJobDay, HistorySettingsForm Form, IReadOnlyList<string> Errors, string? Done, DateTime? ChangesUpTo = null);
