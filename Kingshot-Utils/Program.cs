using System.Text.Encodings.Web;
using System.Text.Unicode;
using AspNet.Security.OAuth.Discord;
using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Security;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.WebEncoders;

// The container's health check: ask the running site for /healthz and exit, before any start-up work (no database, no web host).
if (args.Contains(SelfCheck.Flag))
    return await SelfCheck.RunAsync();

var builder = WebApplication.CreateBuilder(args);

// Kestrel limits can only be read at start-up, so they come from configuration (docs/deploy-oracle.md), not from admin settings.
// A slow client that never finishes its headers, or an idle keep-alive connection, no longer holds a connection for long.
builder.WebHost.ConfigureKestrel(
    (context, options) =>
    {
        options.Limits.RequestHeadersTimeout =
            context.Configuration.GetValue<TimeSpan?>("Kestrel:Limits:RequestHeadersTimeout") ?? TimeSpan.FromSeconds(15);
        options.Limits.KeepAliveTimeout =
            context.Configuration.GetValue<TimeSpan?>("Kestrel:Limits:KeepAliveTimeout") ?? TimeSpan.FromSeconds(120);
    }
);

// Add services to the container.
builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");

// Emit Arabic (and any other script) as-is instead of &#x...; entities.
builder.Services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
// A failing background job is logged by its loop; it must never stop the whole site.
builder.Services.Configure<HostOptions>(o => o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore);
builder.Services.AddControllersWithViews(o => o.Filters.Add<Kingshot_Utils.Audit.AuditFilter>()); // every admin POST and [Audit] action lands in audit_log
builder.Services.Configure<Microsoft.AspNetCore.Mvc.Razor.RazorViewEngineOptions>(o => o.ViewLocationExpanders.Add(new Kingshot_Utils.Features.FeatureViewLocationExpander())); // a feature's views can live in Features/<Name>/Views

// Resolved lazily so test hosts can override configuration; fails with a clear message when Default is missing.
builder.Services.AddSingleton(sp => DbOptions.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<IMySqlDb>(sp => new MySqlDb(sp.GetRequiredService<DbOptions>()));
builder.Services.AddSingleton<MigrationRunner>();
builder.Services.AddSingleton(sp => Kingshot_Utils.Secrets.MasterKey.FromConfiguration(sp.GetRequiredService<IConfiguration>()));

// Keys in MySQL (migration 0002), so restarts don't sign the owner out or break antiforgery tokens.
builder.Services.AddMySqlDataProtection();
builder.Services.AddSingleton<IDomainEventPublisher, InProcessDomainEventPublisher>();
builder.Services.AddSingleton<IAuthorizationHandler, SiteAccessHandler>();
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, AdminAuth.OwnerResultHandler>();
builder.Services.AddAuthorization(o =>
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
builder
    .Services.AddAuthentication(AuthSchemes.User)
    .AddCookie(
        AuthSchemes.User,
        o =>
        {
            o.Cookie.Name = ".KingshotUtils.User";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax; // OAuth providers redirect back cross-site
            o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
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
            o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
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
            o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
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
builder.Services.AddSingleton<AuthProviderStore>();
builder.Services.AddSingleton<ProviderOptionsSetup>();
builder.Services.AddSingleton<IPostConfigureOptions<GoogleOptions>>(sp => sp.GetRequiredService<ProviderOptionsSetup>());
builder.Services.AddSingleton<IPostConfigureOptions<DiscordAuthenticationOptions>>(sp => sp.GetRequiredService<ProviderOptionsSetup>());
builder.Services.AddSingleton<IPostConfigureOptions<FacebookOptions>>(sp => sp.GetRequiredService<ProviderOptionsSetup>());
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped(sp => new CurrentVisitor(
    sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.User,
    sp.GetRequiredService<PlanService>()
));
builder.Services.AddSingleton<PlanService>();
builder.Services.AddSingleton<UserDirectory>();
builder.Services.AddSingleton<Kingshot_Utils.Access.FeatureAccessStore>();
builder.Services.AddScoped<Kingshot_Utils.Access.IAccessService, Kingshot_Utils.Access.AccessService>();
builder.Services.AddScoped<Kingshot_Utils.MightPulse.Storage.RefreshService>();
builder.Services.AddScoped<Kingshot_Utils.Accounts.UserHomeStore>();
builder.Services.AddSingleton<Kingshot_Utils.Accounts.GovernorLinkStore>();
builder.Services.AddSingleton<Kingshot_Utils.Accounts.GovernorClaimStore>();
builder.Services.AddScoped<Kingshot_Utils.Accounts.HomeKingdomResolver>();
builder.Services.AddScoped<Kingshot_Utils.Features.Scout.ScoutHubBuilder>();
builder.Services.AddAdvisor();
builder.Services.AddScoped<Kingshot_Utils.Access.BrowseOtherGate>();
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddSingleton<Kingshot_Utils.Admin.BackupGate>();
builder.Services.AddSingleton<Kingshot_Utils.Admin.IBackupExport, Kingshot_Utils.Admin.MySqlBackupExport>();
builder.Services.AddSingleton<Kingshot_Utils.Accounts.AccountService>();
builder.Services.AddScoped<AdminCredentialService>();
builder.Services.AddSingleton<ISiteSettingsService, SiteSettingsService>();
builder.Services.AddSingleton<SafeSiteSettings>();
builder.Services.AddSingleton<ListFolds>();
builder.Services.AddSingleton<Kingshot_Utils.Audit.AuditLog>();
builder.Services.AddSingleton<Kingshot_Utils.Diagnostics.ErrorLog>();

// Warnings and errors from every category also go to the database (app_log), through a queue the writer drains.
builder.Services.AddSingleton<Kingshot_Utils.Diagnostics.DbLogQueue>();
builder.Services.AddSingleton<ILoggerProvider, Kingshot_Utils.Diagnostics.DbLoggerProvider>();
builder.Services.AddSingleton<Kingshot_Utils.Diagnostics.DbLogWriter>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Diagnostics.DbLogWriter>());
builder.Services.AddSingleton<Kingshot_Utils.Diagnostics.AppLogStore>();
builder.Services.AddSiteTelemetry(builder.Configuration);
builder.Services.AddSingleton<Kingshot_Utils.Traffic.RequestLogWriter>();
builder.Services.AddSingleton<Kingshot_Utils.Traffic.TrafficStats>();
builder.Services.AddSingleton<Kingshot_Utils.Data.SummaryCache>();
builder.Services.AddSingleton<Kingshot_Utils.Access.IpBlockList>();
builder.Services.AddSingleton<Kingshot_Utils.Search.SearchIndex>();
builder.Services.AddSingleton<Kingshot_Utils.Privacy.PlayerRemovals>();
builder.Services.AddSingleton<Kingshot_Utils.History.HistoryStore>();
builder.Services.AddSingleton<Kingshot_Utils.History.WatchlistStore>();
builder.Services.AddSingleton<Kingshot_Utils.History.SnapshotJob>();
builder.Services.AddSingleton<Kingshot_Utils.History.HistoryService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.History.SnapshotJob>());
builder.Services.AddHostedService<Kingshot_Utils.Search.SearchBackfill>();

// Several nodes may share the database: background jobs run only on the node holding the job lock.
builder.Services.AddSingleton<Kingshot_Utils.Jobs.IJobLeadership, Kingshot_Utils.Jobs.MySqlJobLeadership>();
builder.Services.AddSingleton<Kingshot_Utils.Jobs.JobStatus>();
builder.Services.AddSingleton<Kingshot_Utils.Crawler.CrawlerJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Crawler.CrawlerJob>());

// The owner's "rebuild search index" runs here, off the request (it reads every stored copy).
builder.Services.AddSingleton<Kingshot_Utils.Search.SearchRebuildJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Search.SearchRebuildJob>());

// The owner's "start from zero": clears chosen data groups in the background.
builder.Services.AddSingleton<Kingshot_Utils.Data.Reset.IFactoryReset, Kingshot_Utils.Data.Reset.FactoryReset>();
builder.Services.AddSingleton<Kingshot_Utils.Data.Reset.DataReset>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Data.Reset.DataReset>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Traffic.RequestLogWriter>());

// Gift codes: sources read through one fetcher (robots.txt, User-Agent, limits), checked on the owner's schedule.
builder
    .Services.AddHttpClient(Kingshot_Utils.GiftCodes.Sources.GiftCodeFetcher.ClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Sources.IGiftCodeParser, Kingshot_Utils.GiftCodes.Sources.KingshotNetParser>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Sources.IGiftCodeParser, Kingshot_Utils.GiftCodes.Sources.SectionListParser>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Sources.IGiftCodeParser, Kingshot_Utils.GiftCodes.Sources.KingshotOptimizerParser>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Sources.GiftCodeParsers>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Sources.GiftCodeFetcher>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.GiftCodeStore>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.GiftCodeSourceStore>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.GiftCodeCheckService>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.GiftCodeJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.GiftCodes.GiftCodeJob>());

// Gift-code auto-redeem: isolated and best-effort; a broken game service only fills the queue's results.
builder.Services.AddHttpClient(Kingshot_Utils.GiftCodes.Redeem.CenturyGamesRedeemer.ClientName);
builder.Services.AddHttpClient(Kingshot_Utils.Security.RecaptchaValidator.ClientName);
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.IGiftCodeRedeemer, Kingshot_Utils.GiftCodes.Redeem.CenturyGamesRedeemer>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.IRedeemPacer, Kingshot_Utils.GiftCodes.Redeem.RedeemPacer>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.IRedeemExits, Kingshot_Utils.GiftCodes.Redeem.RedeemExits>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.IRedeemProxyChecker, Kingshot_Utils.GiftCodes.Redeem.RedeemProxyChecker>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.RedeemProxyList>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.RedeemProxyTasks>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.RedeemProxySources>();
builder
    // The owner's download wait (up to 120 s) is the only deadline, not HttpClient's default 100 s.
    .Services.AddHttpClient(Kingshot_Utils.GiftCodes.Redeem.RedeemProxySources.ClientName, c => c.Timeout = Timeout.InfiniteTimeSpan)
    .ConfigurePrimaryHttpMessageHandler(Kingshot_Utils.GiftCodes.Redeem.RedeemProxySources.PublicOnlyHandler);
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.GiftRedeemService>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.GiftCodePlayers>();
builder.Services.AddSingleton<Kingshot_Utils.Security.RecaptchaValidator>();

// Game images are stored in the database and served from /img/<hash>; browsers never load them from elsewhere.
builder
    .Services.AddHttpClient(Kingshot_Utils.Images.ImageStore.ClientName)
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<Kingshot_Utils.Images.ImageStore>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Images.ImageStore>());
builder.Services.AddScoped<
    Kingshot_Utils.DomainEvents.IDomainEventHandler<Kingshot_Utils.GiftCodes.GiftCodePublished>,
    Kingshot_Utils.GiftCodes.Redeem.QueueOnGiftCodePublished
>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.GiftCodeRedeemJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.GiftCodes.Redeem.GiftCodeRedeemJob>());
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.GiftCodeExpiryCheck>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.GiftCodeExpiryJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.GiftCodes.Redeem.GiftCodeExpiryJob>());
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Redeem.GiftCodeRosterSync>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.GiftCodes.Redeem.GiftCodeRosterSync>());

// Event sign-ups and the game calendar: owner-defined types, events (one-off or from a repeat rule), sign-ups.
builder.Services.AddSingleton<Kingshot_Utils.Events.EventTypeStore>();
builder.Services.AddSingleton<Kingshot_Utils.Events.EventStore>();
builder.Services.AddSingleton<Kingshot_Utils.Events.SignupService>();
builder.Services.AddSingleton<Kingshot_Utils.Events.LineupService>();
builder.Services.AddSingleton<Kingshot_Utils.Events.GameCalendarService>();
builder.Services.AddSingleton<Kingshot_Utils.Events.EventScheduleJob>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.Events.EventScheduleJob>());

// Bear Hunt tracker: hunts and per-player results, entered or imported by the owner.
builder.Services.AddSingleton<Kingshot_Utils.BearHunt.BearHuntStore>();
builder.Services.AddSingleton<Kingshot_Utils.BearHunt.BearHuntService>();

builder.Services.AddMightPulse(builder.Configuration);
builder.Services.AddHttpClient("api-key-test").RedactLoggedHeaders(h => h.Equals("Authorization", StringComparison.OrdinalIgnoreCase));
builder.Services.AddSingleton<Kingshot_Utils.MightPulse.Keys.ApiKeyStore>();
builder.Services.AddSingleton<Kingshot_Utils.MightPulse.Keys.IApiKeyStore>(sp =>
    sp.GetRequiredService<Kingshot_Utils.MightPulse.Keys.ApiKeyStore>()
);
builder.Services.AddSingleton<Kingshot_Utils.MightPulse.Keys.ApiKeyImporter>();
builder.Services.AddSingleton<Kingshot_Utils.MightPulse.Keys.IApiKeyTester, Kingshot_Utils.MightPulse.Keys.ApiKeyTester>();
builder.Services.AddScoped<Kingshot_Utils.Features.Admin.AdminStatusService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Admin.AdminOverviewStore>();
builder.Services.AddScoped<Kingshot_Utils.Features.Admin.AdminOverviewService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Admin.JobControl>();
builder.Services.AddScoped<Kingshot_Utils.Features.Players.PlayerService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Alliances.AllianceService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Kingdoms.KingdomService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Kvk.KvkService>();
builder.Services.AddSingleton<Kingshot_Utils.Features.Kvk.KvkMatchupIndex>();
builder.Services.AddScoped<Kingshot_Utils.Features.Events.EventsService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Home.HomeService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Home.HomeClaimService>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Runs.ClaimRunStore>();
builder.Services.AddSingleton<Kingshot_Utils.GiftCodes.Runs.ClaimRunWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Kingshot_Utils.GiftCodes.Runs.ClaimRunWorker>());
builder.Services.AddMemoryCache();
builder.Services.AddScoped<Kingshot_Utils.Features.Home.HomeFeedService>();
builder.Services.AddLiveApiRateLimiting();
builder.Services.AddSiteForwardedHeaders(builder.Configuration);

var app = builder.Build();

// Before anything touches the database: refuse to run outside Development with a weak or example owner password.
AdminPasswordGuard.Check(
    app.Configuration["Admin:InitialPassword"],
    app.Environment.IsDevelopment(),
    app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AdminPasswordGuard))
);

// Fail fast, before migrations: no master key (any environment) means no way to read or write stored secrets.
_ = app.Services.GetRequiredService<Kingshot_Utils.Secrets.MasterKey>();

var providerStore = app.Services.GetRequiredService<AuthProviderStore>();
// Start-up database work (migrations, seeding, the caches the first request reads) takes the background pool and its
// 120 s command timeout, not a page's 30 s. The lane ends with this block.
{
    using var startupLane = Kingshot_Utils.Data.DbLane.UseBackground();
    // A factory reset cut off halfway (marker row left in schema_migrations) is finished first, so the runner sees a clean slate.
    await Kingshot_Utils.Data.Reset.FactoryReset.FinishPendingAsync(
        app.Services.GetRequiredService<IMySqlDb>(),
        app.Services.GetRequiredService<ILoggerFactory>().CreateLogger<Kingshot_Utils.Data.Reset.FactoryReset>(),
        app.Lifetime.ApplicationStopping
    );
    await app.Services.GetRequiredService<MigrationRunner>().ApplyPendingAsync(app.Lifetime.ApplicationStopping);
    await app.Services.GetRequiredService<Kingshot_Utils.MightPulse.Keys.ApiKeyImporter>().ImportIfEmptyAsync(app.Lifetime.ApplicationStopping);
    await app.Services.GetRequiredService<Kingshot_Utils.MightPulse.Keys.ApiKeyPool>().ReloadAsync(app.Lifetime.ApplicationStopping);
    await providerStore.ImportFromConfigurationAsync(app.Lifetime.ApplicationStopping);
    await providerStore.LoadAsync(app.Lifetime.ApplicationStopping); // the sync reads (GetAll, IsEnabled, GetCredentials) need the cache filled before the first request
}
_ = app.Services.GetRequiredService<ProviderOptionsSetup>(); // subscribes to store changes so saved credentials reach the handlers

// Configure the HTTP request pipeline.
// A client must not claim the marker the forwarded-headers middleware leaves when it trusted a proxy (the request log
// believes Cloudflare's location headers only when that marker is there).
app.Use(
    (context, next) =>
    {
        context.Request.Headers.Remove("X-Original-For");
        return next(context);
    }
);

// First, so everything after (HSTS, HTTPS redirect, rate limiter, login throttle) sees the real client IP and scheme.
app.UseForwardedHeaders();

// /healthz answers here, before anything that reads settings from the database (Diagnostics/HealthEndpoint.cs).
app.UseHealthz();

// Before the request log and the IP block: an outage in a later middleware still answers with the branded error page.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
else
{
    // Development published through a tunnel: visitors who came through the trusted proxy get the normal error page with
    // its reference, never the developer exception page (stack traces, source lines, headers). Localhost keeps it.
    app.UseWhen(Kingshot_Utils.Security.ProxiedRequest.Is, branch => branch.UseExceptionHandler("/Home/Error"));
}

// An error page is a re-run of the request too and replaces the endpoint; keep the one the request matched for the request log.
app.Use(
    (context, next) =>
    {
        Kingshot_Utils.Traffic.RequestLogMiddleware.KeepOriginalEndpoint(context);
        return next(context);
    }
);

// Right after the real client IP is known, so every request (redirects, static files, errors) is timed and logged.
app.UseMiddleware<Kingshot_Utils.Traffic.RequestLogMiddleware>();

// Blocked addresses get a bare 403 before anything else runs (still recorded by the request log above).
app.UseMiddleware<Kingshot_Utils.Access.IpBlockMiddleware>();

// Security headers on every response from here on: pages, static files, error and status pages.
Kingshot_Utils.Security.SecurityHeaders.UseSecurityHeaders(app, app.Environment.IsDevelopment());

// Just inside the exception handler (the developer page in Development): records an unhandled exception under the
// trace id the error page shows, then rethrows so the page still renders.
app.UseMiddleware<Kingshot_Utils.Diagnostics.ErrorRecordingMiddleware>();

app.UseHttpsRedirection();

// Bodiless 4xx/5xx (unmatched routes, the live-API rate limit) become localized pages in the site layout.
app.UseStatusCodePagesWithReExecute("/status/{0}");

// The re-run of a bodiless error replaces the endpoint; keep the original one for the request log's route.
app.Use(
    (context, next) =>
    {
        Kingshot_Utils.Traffic.RequestLogMiddleware.KeepOriginalEndpoint(context);
        return next(context);
    }
);
app.Use(
    (context, next) =>
    {
        // A missing script, stylesheet or font stays a bare 404 rather than an HTML page.
        if (Path.HasExtension(context.Request.Path.Value) && context.Features.Get<IStatusCodePagesFeature>() is { } pages)
            pages.Enabled = false;
        return next(context);
    }
);
app.UseMiddleware<SiteRequestLocalizationMiddleware>();
app.UseRouting();
app.UseMiddleware<Kingshot_Utils.Diagnostics.RequestDeadlineMiddleware>(); // a request that runs past its deadline is answered 503 (Diagnostics/RequestDeadline.cs)
app.UseVersionedAssetCaching(); // ?v= files: cached for a year (Security/VersionedAssetCaching.cs)

app.UseMiddleware<ProviderCallbackGuard>(); // a disabled provider's callback path is a 404, before its handler can answer
app.UseAuthentication();

// The break-glass Admin cookie counts as an owner everywhere (layout, CurrentVisitor), not only on pages that name its scheme.
app.Use(
    async (context, next) =>
    {
        if (
            !context.User.IsInRole(Roles.Owner)
            && context.Request.Cookies.ContainsKey(AdminAuth.CookieName)
            && await context.AuthenticateAsync(AdminAuth.Scheme) is { Succeeded: true, Principal: { } admin }
        )
        {
            var merged = new System.Security.Claims.ClaimsPrincipal(context.User.Identities.Where(i => i.IsAuthenticated));
            merged.AddIdentities(admin.Identities);
            context.User = merged;
        }

        await next();
    }
);
app.UseAuthorization();
app.UseMiddleware<Kingshot_Utils.Access.HomeLimitExemptionMiddleware>(); // before the limiter: it awaits the reads the live-API partitioner must not block on
app.UseRateLimiter();

// Files are served at the client's pace, so a slow link must not be cut off by the page deadline.
app.MapStaticAssets().AllowAnonymous().WithMetadata(new Kingshot_Utils.Diagnostics.RequestDeadlineAttribute(Kingshot_Utils.Diagnostics.DeadlineKind.None));

app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}").WithStaticAssets();

app.Run();
return 0;

public partial class Program;
