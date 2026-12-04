using Kingshot_Utils.Features.Events;

namespace Kingshot_Utils.Features.Advisor;

public sealed record AdvisorPage(AdvisorAccount Account, AdvisorPlan Plan, CalendarItem? AllianceEvent, AdvisorKingdomEvent? KingdomEvent);
