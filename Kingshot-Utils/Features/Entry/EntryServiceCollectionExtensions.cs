namespace Kingshot_Utils.Features.Entry;

public static class EntryServiceCollectionExtensions
{
    /// <summary>The remembered-kingdom service and the filter that writes its cookie. Needs <c>AddAccounts()</c> (the personal home) and the settings store.</summary>
    public static IServiceCollection AddEntry(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<IEntryContext, EntryContext>();
        services.AddScoped<RememberVisitFilter>();
        return services;
    }
}
