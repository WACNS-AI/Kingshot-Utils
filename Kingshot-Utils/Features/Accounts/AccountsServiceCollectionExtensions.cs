using AspNet.Security.OAuth.Discord;
using Kingshot_Utils.Features.Plans;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Features.Accounts;

public static class AccountsServiceCollectionExtensions
{
    public static IServiceCollection AddAccounts(this IServiceCollection services)
    {
        services.AddSingleton<AuthProviderStore>();
        services.AddSingleton<ProviderOptionsSetup>();
        services.AddSingleton<IPostConfigureOptions<GoogleOptions>>(sp => sp.GetRequiredService<ProviderOptionsSetup>());
        services.AddSingleton<IPostConfigureOptions<DiscordAuthenticationOptions>>(sp => sp.GetRequiredService<ProviderOptionsSetup>());
        services.AddSingleton<IPostConfigureOptions<FacebookOptions>>(sp => sp.GetRequiredService<ProviderOptionsSetup>());
        services.AddScoped(sp => new CurrentVisitor(
            sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.User,
            sp.GetRequiredService<PlanService>()
        ));
        services.AddSingleton<UserDirectory>();
        services.AddScoped<UserHomeStore>();
        services.AddSingleton<GovernorLinkStore>();
        services.AddSingleton<GovernorClaimStore>();
        services.AddScoped<HomeKingdomResolver>();
        services.AddSingleton<AccountService>();
        return services;
    }
}
