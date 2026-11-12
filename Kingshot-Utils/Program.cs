using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllersWithViews();

// Resolved lazily so test hosts can override configuration; fails with a clear message when Default is missing.
builder.Services.AddSingleton(sp => DbOptions.FromConfiguration(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<IMySqlDb>(sp => new MySqlDb(sp.GetRequiredService<DbOptions>()));
builder.Services.AddSingleton<MigrationRunner>();
builder.Services.AddSingleton<ISiteSettingsService, SiteSettingsService>();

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

app.MapStaticAssets();

app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

public partial class Program;
