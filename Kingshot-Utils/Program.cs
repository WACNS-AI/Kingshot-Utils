using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Changelog;
using Kingshot_Utils.Features.FeatureUse;
using Kingshot_Utils.Features.Feedback;
using Kingshot_Utils.Features.Entry;
using Kingshot_Utils.Features.Feeds;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Images;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Targets;
using Kingshot_Utils.Features.Intel.Profile;
using Kingshot_Utils.Features.Intel.Troops;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Mood;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.Features.Refresh;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.Features.Verification;
using Kingshot_Utils.Features.AllianceAccents;
using Kingshot_Utils.Features.ShareCards;
using Kingshot_Utils.Features.Search;
using Kingshot_Utils.Features.ShareChat;
using Kingshot_Utils.GameData;
using Kingshot_Utils.Features.Theming;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Localization.Audit;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Platform;
using Kingshot_Utils.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics;

// The container's health check: ask the running site for /healthz and exit, before any start-up work (no database, no web host).
if (args.Contains(SelfCheck.Flag))
    return await SelfCheck.RunAsync();

// An exception nothing catches ends the process with a non-zero code (Diagnostics/StartupGuard.cs), so Docker restarts it.
Kingshot_Utils.Diagnostics.StartupGuard.ExitOnUnhandled();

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

// The table of contents: what the site is made of, in the order it is registered. The order is not free (see
// ServiceRegistrationOrderTests): hosted services start in registration order, and AddMightPulse only TryAdds the
// SummaryCache and TimeProvider that the platform section registers first. A new feature adds one Add<Name>() line below.
var services = builder.Services;

// Platform: what every feature stands on (Platform/PlatformServiceCollectionExtensions.cs).
services.AddSiteCore();
services.AddSiteSettings();
services.AddSiteAccess(builder.Environment);
services.AddSiteDiagnostics(builder.Configuration);
services.AddLiveApiRateLimiting();
services.AddSiteForwardedHeaders(builder.Configuration);

// Features that start no background job.
services.AddAccounts();
services.AddEntry(); // the remembered kingdom (kc_last); reads the personal home from Accounts
services.AddEligibility(); // one rule for who may register, redeem, claim, sign up (after Me; the gift-code, sign-up and Home services call it)
services.AddPlans();
services.AddGameData();
services.AddAdvisor();
services.AddTheming();
services.AddAllianceAccents();
services.AddShareCards();
services.AddSiteSearch();
services.AddMood();

// History's job starts before the platform's maintenance jobs, so it is registered first.
services.AddHistory();
services.AddInsights();
services.AddChanges();
services.AddTroops();
services.AddTargets();
services.AddProfile();
services.AddTransfers();
services.AddSiteJobs();
services.AddSiteTraffic();

// Game data and the features built on it (jobs here start in this order).
services.AddGiftCodes();
services.AddImages(); // game images are stored in the database and served from /img/<hash>; browsers never load them from elsewhere
services.AddGiftCodeWorkers();
services.AddEvents();
services.AddNotifications(); // fan-out, delivery and retention jobs; after the features whose events it listens to
services.AddBearHunt();
services.AddSchedule();
services.AddSingleton<Kingshot_Utils.Features.Shell.DayStripBuilder>();
services.AddShareChat(); // "Copy for chat": after the features whose data its sources read
services.AddFeatureUse(); // K4a: weekly page counts by language and role, no personal data (Features/FeatureUse)
services.AddFeedback(); // stage 1: "Was this useful?" counters on verdict lines and members' notes (Features/Feedback)
services.AddChangelog(); // what's new, the "new" dots, and the job that announces scheduled entries
services.AddMightPulse(builder.Configuration);
services.AddMightPulseKeys();
services.AddRefresh();
services.AddFeeds(); // the kingdom feeds' loading on page view
services.AddQuota(); // the planner, its consumers and the daily plan record (its job starts after the refresh jobs)

// Admin, then the pages that read the stored data.
services.AddAdminSite();
services.AddLanguageAudit(); // /admin/languages: resource, site name and event type texts per language (Localization/Audit)
services.AddVerification(); // rename-code verification (S8-d); its sweep starts after the quota job
Kingshot_Utils.Features.Privacy.PrivacyServiceCollectionExtensions.AddPrivacy(services); // privacy catalog, per-user stores and the receipt sweep (S8-e)
services.AddScoped<Kingshot_Utils.Features.Players.PlayerService>(); // the lookup services the player, alliance and kingdom pages read
services.AddScoped<Kingshot_Utils.Features.Alliances.AllianceService>();
services.AddScoped<Kingshot_Utils.Features.Alliances.Roster.AllianceToolService>();
services.AddScoped<Kingshot_Utils.Features.Kingdoms.KingdomService>();
services.AddScoped<Kingshot_Utils.Features.Kingdoms.KingdomListStore>();
services.AddKvk();
services.AddHome();
services.AddClaimRuns(); // its worker is the last hosted service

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
// 120 s command timeout, not a page's 30 s. The lane ends with this block. After a server reboot MySQL can come up later
// than the app, so it first waits for the database (Database:StartupWaitSeconds, default 3 minutes), and a start-up that
// still fails ends the process with exit code 1 (Diagnostics/StartupGuard.cs) so the restart policy brings it back.
await Kingshot_Utils.Diagnostics.StartupGuard.RunAsync(
    async () =>
    {
        using var startupLane = Kingshot_Utils.Data.DbLane.UseBackground();
        await Kingshot_Utils.Data.StartupDatabaseWait.WaitAsync(
            app.Services.GetRequiredService<IMySqlDb>(),
            Kingshot_Utils.Data.StartupDatabaseWait.MaxWaitFrom(app.Configuration),
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Kingshot_Utils.Data.StartupDatabaseWait)),
            ct: app.Lifetime.ApplicationStopping
        );
        // A factory reset cut off halfway (marker row left in schema_migrations) is finished first, so the runner sees a clean slate.
        await Kingshot_Utils.Data.Reset.FactoryReset.FinishPendingAsync(
            app.Services.GetRequiredService<IMySqlDb>(),
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger<Kingshot_Utils.Data.Reset.FactoryReset>(),
            app.Lifetime.ApplicationStopping
        );
        await app.Services.GetRequiredService<MigrationRunner>().ApplyPendingAsync(app.Lifetime.ApplicationStopping);
        await app
            .Services.GetRequiredService<Kingshot_Utils.MightPulse.Keys.ApiKeyImporter>()
            .ImportIfEmptyAsync(app.Lifetime.ApplicationStopping);
        await app.Services.GetRequiredService<Kingshot_Utils.MightPulse.Keys.ApiKeyPool>().ReloadAsync(app.Lifetime.ApplicationStopping);
        await providerStore.ImportFromConfigurationAsync(app.Lifetime.ApplicationStopping);
        await providerStore.LoadAsync(app.Lifetime.ApplicationStopping); // the sync reads (GetAll, IsEnabled, GetCredentials) need the cache filled before the first request
    },
    app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup")
);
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

// Counts the pages shown per feature, week, language and role (no address or id); outside localization and auth so it sees their results afterwards.
app.UseMiddleware<FeatureUseMiddleware>();

// Blocked addresses get a bare 403 before anything else runs (still recorded by the request log above).
app.UseMiddleware<Kingshot_Utils.Features.Access.IpBlockMiddleware>();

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
app.UseMiddleware<Kingshot_Utils.Features.Shell.LegacyRedirectMiddleware>(); // old, moved addresses answer with a redirect before routing (Features/Shell/LegacyRedirects.cs)
app.UseMiddleware<NumberStyleMiddleware>(); // the language's number style on CurrentCulture, so every ToString("N0") prints like the helpers (Localization/LanguageNumberStyles.cs)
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
app.UseMiddleware<Kingshot_Utils.Features.ViewAs.ViewAsMiddleware>(); // "View as user": the one place the visitor is swapped (Features/ViewAs)
app.UseAuthorization();
app.UseMiddleware<Kingshot_Utils.Features.Me.UserLocaleMiddleware>(); // a signed-in user's saved language on a device with no language cookie (Features/Me)
app.UseMiddleware<Kingshot_Utils.Features.ViewAs.ViewAsReassertMiddleware>(); // a scheme-named [Authorize] re-reads the owner's cookie; put the target back
app.UseMiddleware<Kingshot_Utils.Features.Access.HomeLimitExemptionMiddleware>(); // before the limiter: it awaits the reads the live-API partitioner must not block on
app.UseRateLimiter();

// Files are served at the client's pace, so a slow link must not be cut off by the page deadline.
app.MapStaticAssets()
    .AllowAnonymous()
    .WithMetadata(new Kingshot_Utils.Diagnostics.RequestDeadlineAttribute(Kingshot_Utils.Diagnostics.DeadlineKind.None));

app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}").WithStaticAssets();

app.Run();
return 0;

public partial class Program;
