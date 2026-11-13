using Kingshot_Utils.Access;
using Kingshot_Utils.Admin;
using Microsoft.AspNetCore.Authentication.Cookies;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.WebEncoders;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Diagnostics;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");
// Emit Arabic (and any other script) as-is instead of &#x...; entities.
builder.Services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
builder.Services.AddControllersWithViews();

// Resolved lazily so test hosts can override configuration; fails with a clear message when Default is missing.
builder.Services.AddSingleton(sp => DbOptions.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<IMySqlDb>(sp => new MySqlDb(sp.GetRequiredService<DbOptions>()));
builder.Services.AddSingleton<MigrationRunner>();
builder.Services.AddSingleton(sp => Kingshot_Utils.Secrets.MasterKey.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
// Keys in MySQL (migration 0002), so restarts don't sign the owner out or break antiforgery tokens.
builder.Services.AddMySqlDataProtection();
builder.Services.AddSingleton<IDomainEventPublisher, InProcessDomainEventPublisher>();
builder.Services.AddSingleton<IAuthorizationHandler, SiteAccessHandler>();
builder.Services.AddAuthorization(o =>
{
    var site = new AuthorizationPolicyBuilder().AddRequirements(new SiteAccessRequirement()).Build();
    o.AddPolicy(AccessPolicies.Site, site);
    o.FallbackPolicy = site;
    o.AddPolicy(AdminAuth.OwnerPolicy, new AuthorizationPolicyBuilder(AdminAuth.Scheme).RequireAuthenticatedUser().Build());
});
builder.Services.AddAuthentication(AdminAuth.Scheme)
    .AddCookie(AdminAuth.Scheme, o =>
    {
        o.Cookie.Name = ".KingshotUtils.Admin";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        o.LoginPath = AdminAuth.LoginPath;
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
    });
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddSingleton<Kingshot_Utils.Accounts.AccountService>();
builder.Services.AddScoped<AdminCredentialService>();
builder.Services.AddSingleton<ISiteSettingsService, SiteSettingsService>();
builder.Services.AddSingleton<SafeSiteSettings>();

builder.Services.AddMightPulse(builder.Configuration);
builder.Services.AddHttpClient("api-key-test").RedactLoggedHeaders(h => h.Equals("Authorization", StringComparison.OrdinalIgnoreCase));
builder.Services.AddSingleton<Kingshot_Utils.MightPulse.Keys.ApiKeyStore>();
builder.Services.AddSingleton<Kingshot_Utils.MightPulse.Keys.IApiKeyStore>(sp => sp.GetRequiredService<Kingshot_Utils.MightPulse.Keys.ApiKeyStore>());
builder.Services.AddSingleton<Kingshot_Utils.MightPulse.Keys.ApiKeyImporter>();
builder.Services.AddSingleton<Kingshot_Utils.MightPulse.Keys.IApiKeyTester, Kingshot_Utils.MightPulse.Keys.ApiKeyTester>();
builder.Services.AddScoped<Kingshot_Utils.Features.Admin.AdminStatusService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Players.PlayerService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Alliances.AllianceService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Kingdoms.KingdomService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Kvk.KvkService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Events.EventsService>();
builder.Services.AddScoped<Kingshot_Utils.Features.Home.HomeService>();
builder.Services.AddLiveApiRateLimiting();
builder.Services.AddSiteForwardedHeaders(builder.Configuration);

var app = builder.Build();

// Before anything touches the database: refuse to run outside Development with a weak or example owner password.
AdminPasswordGuard.Check(app.Configuration["Admin:InitialPassword"], app.Environment.IsDevelopment(),
    app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AdminPasswordGuard)));

// Fail fast, before migrations: no master key (any environment) means no way to read or write stored secrets.
_ = app.Services.GetRequiredService<Kingshot_Utils.Secrets.MasterKey>();

await app.Services.GetRequiredService<MigrationRunner>().ApplyPendingAsync(app.Lifetime.ApplicationStopping);
await app.Services.GetRequiredService<Kingshot_Utils.MightPulse.Keys.ApiKeyImporter>().ImportIfEmptyAsync(app.Lifetime.ApplicationStopping);
await app.Services.GetRequiredService<Kingshot_Utils.MightPulse.Keys.ApiKeyPool>().ReloadAsync(app.Lifetime.ApplicationStopping);

// Configure the HTTP request pipeline.
// First, so everything after (HSTS, HTTPS redirect, rate limiter, login throttle) sees the real client IP and scheme.
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
// Bodiless 4xx/5xx (unmatched routes, the live-API rate limit) become localized pages in the site layout.
app.UseStatusCodePagesWithReExecute("/status/{0}");
app.Use((context, next) =>
{
    // A missing script, stylesheet or font stays a bare 404 rather than an HTML page.
    if (Path.HasExtension(context.Request.Path.Value) && context.Features.Get<IStatusCodePagesFeature>() is { } pages)
        pages.Enabled = false;
    return next(context);
});
app.UseMiddleware<SiteRequestLocalizationMiddleware>();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapStaticAssets().AllowAnonymous();

app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program;
