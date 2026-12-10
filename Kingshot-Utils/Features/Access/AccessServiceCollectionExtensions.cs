using System.Text.Encodings.Web;
using System.Text.Unicode;
using AspNet.Security.OAuth.Discord;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Staging;
using Kingshot_Utils.Security;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.WebEncoders;

namespace Kingshot_Utils.Features.Access;

/// <summary>
/// Who may see what. Access is shared by every area, so it has its own feature folder. Program.cs calls
/// <see cref="AddSiteAccess"/> in the platform section; its place in the order is pinned by ServiceRegistrationOrderTests.
/// </summary>
public static class AccessServiceCollectionExtensions
{
    /// <summary>Who may see what: the authorization policies, the three sign-in cookies and providers, feature access, the IP block list, the login throttle and reCAPTCHA.</summary>
    public static IServiceCollection AddSiteAccess(this IServiceCollection services, IHostEnvironment environment)
    {
        services.AddSingleton<IAuthorizationHandler, SiteAccessHandler>();
        services.AddSingleton<ManagerAccess>();
        services.AddSingleton<IAuthorizationHandler, AdminAuth.StaffHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AdminAuth.OwnerResultHandler>();
        services.AddAuthorization(o =>
        {
            var site = new AuthorizationPolicyBuilder().AddRequirements(new SiteAccessRequirement()).Build();
            o.AddPolicy(AccessPolicies.Site, site);
            o.FallbackPolicy = site;
            o.AddPolicy(AdminAuth.OwnerPolicy, AdminAuth.BuildOwnerPolicy());
            o.AddPolicy(AdminAuth.StaffPolicy, AdminAuth.BuildStaffPolicy());
            o.AddPolicy(AdminAuth.StaffChangePolicy, AdminAuth.BuildStaffChangePolicy());
            o.AddPolicy(AdminAuth.EventManagerPolicy, AdminAuth.BuildEventManagerPolicy());
            o.AddPolicy(AdminAuth.HistoryManagerPolicy, AdminAuth.BuildHistoryManagerPolicy());
            o.AddPolicy(AdminAuth.BearHuntManagerPolicy, AdminAuth.BuildBearHuntManagerPolicy());
        });

        // "User" (the site cookie) is the default scheme; the owner's Admin cookie stays a separate scheme that the Owner policy names explicitly.
        var securePolicy = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        services
            .AddAuthentication(AuthSchemes.User)
            .AddCookie(
                AuthSchemes.User,
                o =>
                {
                    o.Cookie.Name = ".KingshotUtils.User";
                    o.Cookie.HttpOnly = true;
                    o.Cookie.SameSite = SameSiteMode.Lax; // OAuth providers redirect back cross-site
                    o.Cookie.SecurePolicy = securePolicy;
                    o.LoginPath = "/signin";
                    o.ReturnUrlParameter = "returnUrl";
                    o.ExpireTimeSpan = TimeSpan.FromDays(30);
                    o.SlidingExpiration = true;
                    o.Events.OnValidatePrincipal = SecurityStampValidator.ValidateAsync;
                }
            )
            .AddCookie(
                AdminAuth.Scheme,
                o =>
                {
                    o.Cookie.Name = AdminAuth.CookieName;
                    o.Cookie.HttpOnly = true;
                    o.Cookie.SameSite = SameSiteMode.Strict;
                    o.Cookie.SecurePolicy = securePolicy;
                    o.LoginPath = AdminAuth.LoginPath;
                    o.ExpireTimeSpan = TimeSpan.FromHours(8);
                    o.SlidingExpiration = true;
                }
            )
            // Temporary cookie for the OAuth round-trip; the provider handlers sign in here and /signin/callback reads it.
            .AddCookie(
                AuthSchemes.External,
                o =>
                {
                    o.Cookie.Name = ".KingshotUtils.External";
                    o.Cookie.HttpOnly = true;
                    o.Cookie.SameSite = SameSiteMode.Lax; // the provider redirects back cross-site
                    o.Cookie.SecurePolicy = securePolicy;
                    o.ExpireTimeSpan = TimeSpan.FromMinutes(10);
                }
            )
            // Client ID and secret come from AuthProviderStore (ProviderOptionsSetup); the first two lines here only shape the handlers.
            .AddGoogle(
                AuthProviders.Google,
                o =>
                {
                    o.SignInScheme = AuthSchemes.External;
                    o.CallbackPath = ProviderCallbackGuard.CallbackPath(AuthProviders.Google);
                    ProviderSignInEvents.Attach(o);
                    o.ClaimActions.MapCustomJson("email_verified", ProviderClaims.Verified("email_verified"));
                }
            )
            .AddDiscord(
                AuthProviders.Discord,
                o =>
                {
                    o.SignInScheme = AuthSchemes.External;
                    o.CallbackPath = ProviderCallbackGuard.CallbackPath(AuthProviders.Discord);
                    ProviderSignInEvents.Attach(o);
                    o.Scope.Clear();
                    o.Scope.Add("identify");
                    o.Scope.Add("email");
                    o.ClaimActions.MapCustomJson("urn:discord:verified", ProviderClaims.Verified("verified"));
                    o.ClaimActions.MapCustomJson(ProviderClaims.DiscordAvatarUrl, ProviderClaims.DiscordAvatar);
                }
            )
            .AddFacebook(
                AuthProviders.Facebook,
                o =>
                {
                    o.SignInScheme = AuthSchemes.External;
                    o.CallbackPath = ProviderCallbackGuard.CallbackPath(AuthProviders.Facebook);
                    ProviderSignInEvents.Attach(o);
                    o.Scope.Clear();
                    o.Scope.Add("email");
                    o.Fields.Clear();
                    foreach (var field in new[] { "id", "name", "email", "picture" })
                        o.Fields.Add(field);
                    o.ClaimActions.MapCustomJson("picture", ProviderClaims.FacebookPicture);
                }
            );
        // On the staging site the providers' own backchannel clients are cut off like every other outgoing client.
        services.AddStagingBackchannel<GoogleOptions>();
        services.AddStagingBackchannel<DiscordAuthenticationOptions>();
        services.AddStagingBackchannel<FacebookOptions>();

        services.AddSingleton<FeatureAccessStore>();
        services.AddSingleton<FeatureAcceptanceStore>();
        services.AddScoped<IAccessService, AccessService>();
        services.AddScoped<Kingshot_Utils.Features.Sensitive.ISensitiveData, Kingshot_Utils.Features.Sensitive.SensitiveData>();
        services.AddScoped<BrowseOtherGate>();
        services.AddSingleton<Kingshot_Utils.Features.Access.Preview.PreviewBuilder>();
        services.AddSingleton<LoginThrottle>();
        services.AddScoped<AdminCredentialService>();
        services.AddSingleton<IpBlockList>();
        services.AddHttpClient(RecaptchaValidator.ClientName);
        services.AddSingleton<RecaptchaValidator>();
        return services;
    }
}
