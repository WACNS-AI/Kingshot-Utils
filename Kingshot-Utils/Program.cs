using Kingshot_Utils.Access;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Microsoft.AspNetCore.Authorization;
using Kingshot_Utils.Settings;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();

// Resolved lazily so test hosts can override configuration; fails with a clear message when Default is missing.
builder.Services.AddSingleton(sp => DbOptions.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<IMySqlDb>(sp => new MySqlDb(sp.GetRequiredService<DbOptions>()));
builder.Services.AddSingleton<MigrationRunner>();
builder.Services.AddSingleton<IDomainEventPublisher, InProcessDomainEventPublisher>();
builder.Services.AddSingleton<IAuthorizationHandler, SiteAccessHandler>();
builder.Services.AddAuthorization(o =>
{
    var site = new AuthorizationPolicyBuilder().AddRequirements(new SiteAccessRequirement()).Build();
    o.AddPolicy(AccessPolicies.Site, site);
    o.FallbackPolicy = site;
});
builder.Services.AddSingleton<ISiteSettingsService, SiteSettingsService>();

builder.Services.Configure<Kingshot_Utils.MightPulse.MightPulseOptions>(
    builder.Configuration.GetSection(Kingshot_Utils.MightPulse.MightPulseOptions.SectionName));
builder.Services.AddHttpClient<Kingshot_Utils.MightPulse.MightPulseHttpClient>((sp, http) =>
{
    var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<Kingshot_Utils.MightPulse.MightPulseOptions>>().Value;
    http.Timeout = o.Timeout;
});
builder.Services.AddTransient<Kingshot_Utils.MightPulse.IMightPulseClient>(
    sp => sp.GetRequiredService<Kingshot_Utils.MightPulse.MightPulseHttpClient>());

var app = builder.Build();

await app.Services.GetRequiredService<MigrationRunner>().ApplyPendingAsync(app.Lifetime.ApplicationStopping);

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets().AllowAnonymous();

app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program;
