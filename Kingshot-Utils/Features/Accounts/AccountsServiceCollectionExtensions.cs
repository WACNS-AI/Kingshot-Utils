using AspNet.Security.OAuth.Discord;
using Kingshot_Utils.Features.Plans;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication;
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
        // While the owner views as a user the visitor is that user (ViewAsMiddleware keeps the state in HttpContext.Items); the
        // state is read first because a scoped visitor may be resolved before the middleware's swap of HttpContext.User is visible.
        services.AddScoped(sp =>
        {
            var http = sp.GetRequiredService<IHttpContextAccessor>().HttpContext;
            return new CurrentVisitor(ViewAs.ViewAsState.Of(http)?.Principal ?? http?.User, sp.GetRequiredService<PlanService>());
        });
        // Wrap the stock authentication service (registered by AddSiteAccess, which runs before this) so a scheme-named endpoint sees the target.
        services.AddScoped<IAuthenticationService>(sp =>
            new ViewAs.ViewAsAuthenticationService(ActivatorUtilities.CreateInstance<AuthenticationService>(sp))
        );
        services.AddSingleton<ViewAs.ViewAsStore>();
        services.AddSingleton<ViewAs.ViewAsTicketCodec>();
        services.AddScoped<ViewAs.ViewAsService>();
        services.AddSingleton<UserDirectory>();
        services.AddScoped<UserHomeStore>();
        services.AddSingleton<GovernorLinkStore>();
        services.AddScoped<GovernorLinkFlow>();
        services.AddSingleton<Me.GovernorVerification>();
        services.AddSingleton<Me.IGovernorVerification>(sp => sp.GetRequiredService<Me.GovernorVerification>());
        services.AddSingleton<GovernorClaimStore>();
        services.AddScoped<HomeKingdomResolver>();
        Me.MeServiceCollectionExtensions.AddMeContext(services);
        services.AddSingleton<AccountService>();
        services.AddSingleton<PasswordAccountService>();
        return services;
    }
}
