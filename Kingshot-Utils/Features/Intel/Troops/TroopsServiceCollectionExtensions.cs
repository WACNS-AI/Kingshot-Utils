
namespace Kingshot_Utils.Features.Intel.Troops;

public static class TroopsServiceCollectionExtensions
{
    /// <summary>Troop tiers (spec S4-c): the store. The quota consumer is found by <c>AddQuota</c>; the opt-out handler is <c>IntelOptOutHandler</c>.</summary>
    public static IServiceCollection AddTroops(this IServiceCollection services)
    {
        services.AddSingleton<TroopStore>();
        return services;
    }
}
