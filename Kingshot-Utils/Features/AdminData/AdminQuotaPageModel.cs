using Kingshot_Utils.Features.Quota;

namespace Kingshot_Utils.Features.AdminData;

/// <summary>The quota planner page: the plan (stored settings, or the what-if the visitor ticked), the day-by-day record and the switch state of the site's API.</summary>
public sealed record AdminQuotaPageModel(QuotaPlan Plan, IReadOnlyList<QuotaPlanDayTotal> History, int HistoryDays);
