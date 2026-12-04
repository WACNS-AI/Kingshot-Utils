using Kingshot_Utils.Events;

namespace Kingshot_Utils.Features.Advisor;

public sealed record AdvisorPage(AdvisorAccount Account, AdvisorPlan Plan, CalendarItem? AllianceEvent, AdvisorKingdomEvent? KingdomEvent);
