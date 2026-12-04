using System.Text.Encodings.Web;
using System.Text.Unicode;
using AspNet.Security.OAuth.Discord;
using Kingshot_Utils.Access;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Localization;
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

namespace Kingshot_Utils.Platform;

/// <summary>
/// What every feature stands on, in the order Program.cs calls it. The order is not free: hosted services start in the
/// order they are registered (<see cref="AddSiteDiagnostics"/>, then the features' jobs, then <see cref="AddSiteJobs"/>
/// and <see cref="AddSiteTraffic"/>), and <see cref="AddSiteTraffic"/> must run before <c>AddMightPulse</c> because that
/// one only TryAdds the <see cref="SummaryCache"/> and the <see cref="TimeProvider"/>. ServiceRegistrationOrderTests pins both.
/// </summary>
public static class PlatformServiceCollectionExtensions
{
    /// <summary>Localization, encoding, MVC (with the audit filter and the per-feature view folders), the database, migrations, secrets, data-protection keys and domain events.</summary>
    public static IServiceCollection AddSiteCore(this IServiceCollection services)
    {
        services.AddLocalization(o => o.ResourcesPath = "Resources");

        // Emit Arabic (and any other script) as-is instead of &#x...; entities.
        services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
        // A failing background job is logged by its loop; it must never stop the whole site.
        services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);
        services.AddControllersWithViews(o => o.Filters.Add<Kingshot_Utils.Audit.AuditFilter>()); // every admin POST and [Audit] action lands in audit_log
        services.Configure<RazorViewEngineOptions>(o => o.ViewLocationExpanders.Add(new Kingshot_Utils.Features.FeatureViewLocationExpander())); // a feature's views can live in Features/<Name>/Views

        // Resolved lazily so test hosts can override configuration; fails with a clear message when Default is missing.
        services.AddSingleton(sp => DbOptions.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
        services.AddSingleton<IMySqlDb>(sp => new MySqlDb(sp.GetRequiredService<DbOptions>()));
        services.AddSingleton<MigrationRunner>();
        services.AddSingleton(sp => Kingshot_Utils.Secrets.MasterKey.FromConfiguration(sp.GetRequiredService<IConfiguration>()));

        // Keys in MySQL (migration 0002), so restarts don't sign the owner out or break antiforgery tokens.
        services.AddMySqlDataProtection();
        services.AddSingleton<IDomainEventPublisher, InProcessDomainEventPublisher>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.AddMemoryCache();
        return services;
    }

    /// <summary>The admin-editable settings every feature reads its limits from.</summary>
    public static IServiceCollection AddSiteSettings(this IServiceCollection services)
    {
        services.AddSingleton<ISiteSettingsService, SiteSettingsService>();
        services.AddSingleton<SafeSiteSettings>();
        services.AddSingleton<ListFolds>();
        return services;
    }

    /// <summary>Who may see what: the authorization policies, the three sign-in cookies and providers, feature access, the IP block list, the login throttle and reCAPTCHA.</summary>
    public static IServiceCollection AddSiteAccess(this IServiceCollection services, IHostEnvironment environment)
    {
        services.AddSingleton<IAuthorizationHandler, SiteAccessHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AdminAuth.OwnerResultHandler>();
        services.AddAuthorization(o =>
        {
            var site = new AuthorizationPolicyBuilder().AddRequirements(new SiteAccessRequirement()).Build();
            o.AddPolicy(AccessPolicies.Site, site);
            o.FallbackPolicy = site;
            o.AddPolicy(AdminAuth.OwnerPolicy, AdminAuth.BuildOwnerPolicy());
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

        services.AddSingleton<FeatureAccessStore>();
        services.AddScoped<IAccessService, AccessService>();
        services.AddScoped<BrowseOtherGate>();
        services.AddSingleton<LoginThrottle>();
        services.AddScoped<AdminCredentialService>();
        services.AddSingleton<IpBlockList>();
        services.AddHttpClient(RecaptchaValidator.ClientName);
        services.AddSingleton<RecaptchaValidator>();
        return services;
    }

    /// <summary>The audit log, the error log, the database log (its writer is the first hosted service) and telemetry.</summary>
    public static IServiceCollection AddSiteDiagnostics(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<Kingshot_Utils.Audit.AuditLog>();
        services.AddSingleton<ErrorLog>();

        // Warnings and errors from every category also go to the database (app_log), through a queue the writer drains.
        services.AddSingleton<DbLogQueue>();
        services.AddSingleton<ILoggerProvider, DbLoggerProvider>();
        services.AddSingleton<DbLogWriter>();
        services.AddHostedService(sp => sp.GetRequiredService<DbLogWriter>());
        services.AddSingleton<AppLogStore>();
        services.AddSiteTelemetry(configuration);
        return services;
    }

    /// <summary>The search index, the crawler and the owner's maintenance jobs; one node holds the job lock and runs them (their hosted services start after the History job).</summary>
    public static IServiceCollection AddSiteJobs(this IServiceCollection services)
    {
        services.AddSingleton<Kingshot_Utils.Search.SearchIndex>();
        services.AddSingleton<Kingshot_Utils.Privacy.PlayerRemovals>();
        services.AddHostedService<Kingshot_Utils.Search.SearchBackfill>();

        // Several nodes may share the database: background jobs run only on the node holding the job lock.
        services.AddSingleton<Kingshot_Utils.Jobs.IJobLeadership, Kingshot_Utils.Jobs.MySqlJobLeadership>();
        services.AddSingleton<Kingshot_Utils.Jobs.JobStatus>();
        services.AddSingleton<Kingshot_Utils.Crawler.CrawlerJob>();
        services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Crawler.CrawlerJob>());

        // The owner's "rebuild search index" runs here, off the request (it reads every stored copy).
        services.AddSingleton<Kingshot_Utils.Search.SearchRebuildJob>();
        services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Search.SearchRebuildJob>());

        // The owner's "start from zero": clears chosen data groups in the background.
        services.AddSingleton<Kingshot_Utils.Data.Reset.IFactoryReset, Kingshot_Utils.Data.Reset.FactoryReset>();
        services.AddSingleton<Kingshot_Utils.Data.Reset.DataReset>();
        services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Data.Reset.DataReset>());
        return services;
    }

    /// <summary>The request log and the traffic numbers read from it, plus the summary cache (must be registered before <c>AddMightPulse</c>, which only TryAdds it).</summary>
    public static IServiceCollection AddSiteTraffic(this IServiceCollection services)
    {
        services.AddSingleton<Kingshot_Utils.Traffic.RequestLogWriter>();
        services.AddSingleton<Kingshot_Utils.Traffic.TrafficStats>();
        services.AddSingleton<SummaryCache>();
        services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Traffic.RequestLogWriter>());
        return services;
    }
}
