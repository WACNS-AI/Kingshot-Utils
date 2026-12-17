using System.Globalization;
using System.Reflection;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Journeys.PhoneChecks;

/// <summary>
/// The seeded site the phone checks (tests/phone, .github/workflows/phone-checks.yml) drive through a phone's own browser: Chrome
/// on an Android emulator and Safari on an iOS simulator, run by Maestro on GitHub Actions. It is not a journey: it boots the same
/// seeded site the journeys use (<see cref="SeededSite"/>) on a fixed port, writes a "ready" file, and keeps serving until a "stop"
/// file appears. It runs only when PHONE_CHECKS_HOST names the folder for those files; everywhere else it is reported as skipped,
/// so the journeys' own run lists it and moves on.
/// <para>
/// A phone's browser can only open links, so the host adds GET helpers the checks start from (test code: nothing like them exists
/// in the app). <c>/__phone/start?as=guest|user|fresh&amp;lang=en|ar&amp;to=/path</c> signs out, sets the language cookie, signs in
/// as the seeded visitor (<c>user</c>) or a brand-new account with nothing linked or tracked (<c>fresh</c>), and goes to
/// <c>to</c>. <c>/__phone/settings?Name=value</c> changes one site setting for the states the checklist asks about (no home kingdom,
/// say) and <c>/__phone/reset</c> puts every setting back as seeded.
/// </para>
/// </summary>
public sealed class PhoneChecksHost
{
    public const string FolderVariable = "PHONE_CHECKS_HOST";

    [PhoneChecksHostFact]
    public async Task Serve_the_seeded_site_for_the_phone_checks()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable)!;
        Directory.CreateDirectory(folder);
        var port = int.Parse(Environment.GetEnvironmentVariable("PHONE_CHECKS_PORT") ?? "5080", CultureInfo.InvariantCulture);
        var minutes = int.Parse(Environment.GetEnvironmentVariable("PHONE_CHECKS_MINUTES") ?? "60", CultureInfo.InvariantCulture);
        var address = $"http://127.0.0.1:{port}";

        await using var seeded = await SeededSite.CreateAsync(factory =>
        {
            factory.UseKestrel(port);
            factory.ClientOptions.BaseAddress = new Uri(address);
            factory.ConfigureTestServices(s =>
            {
                s.AddTransient<IStartupFilter, PhoneHelpers>();
                // The live site is https, so its sign-in cookies are Secure. This test site is plain http, and a phone's
                // browser (the emulator's Chrome, Safari) drops a Secure cookie that comes over http even from localhost: the
                // test site sends them as the request came (as the site does in Development), or no signed-in check could run.
                foreach (var scheme in new[] { AuthSchemes.User, AuthSchemes.Admin, AuthSchemes.External })
                    s.PostConfigure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(
                        scheme,
                        o => o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest
                    );
                // Maestro opens every address as a link handed over by another app, which a browser treats as coming from
                // another site, so it never sends a SameSite=Strict cookie with it: the owner's break-glass cookie is sent
                // like the visitors' (Lax) here, or each owner check would land back on the sign-in page.
                s.PostConfigure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(
                    AuthSchemes.Admin,
                    o => o.Cookie.SameSite = SameSiteMode.Lax
                );
            });
        });

        // One phone's browser makes every request, so the visitor limits (60 page requests a minute by default) would cut a
        // check short with 429 pages; as for the journeys, the test site takes the largest values the admin settings allow.
        var settings = seeded.Factory.Services.GetRequiredService<ISiteSettingsService>();
        var raised = (await settings.GetAsync()) with
        {
            GlobalPerIpPermitsPerMinute = SiteSettings.MaxGlobalPerIpPermitsPerMinute,
            PerIpPermitsPerMinute = SiteSettings.MaxPerIpPermitsPerMinute,
            ImagePerIpPermitsPerMinute = SiteSettings.MaxImagePerIpPermitsPerMinute,
        };
        await settings.SaveAsync(raised);
        PhoneHelpers.Seeded = raised;

        // As on the live site, a sign-in provider is switched on, so signed-out pages offer sign-in (the Track button, the
        // sign-in notices). No provider is ever reached: the checks sign in through /__phone/start. A provider switches on only
        // with a client id and secret, so it gets made-up ones first (nothing ever sends them anywhere).
        var providers = seeded.Factory.Services.GetRequiredService<AuthProviderStore>();
        await providers.SaveAsync(AuthProviders.Google, "phone-checks-made-up-client", "phone-checks-made-up-secret");
        if (!await providers.SetEnabledAsync(AuthProviders.Google, true))
            throw new InvalidOperationException("The test site could not switch a sign-in provider on.");

        // As in JourneySite: the seeded claim run's lease would lapse after two minutes; keep it alive while serving.
        var runs = seeded.Factory.Services.GetRequiredService<Kingshot_Utils.Features.GiftCodes.Runs.ClaimRunStore>();

        var lines = new[]
        {
            $"BASE_URL={address}",
            $"PLAYER_ID={SeededSite.PlayerId}",
            $"PLAYER_NAME={SeededSite.PlayerName}",
            $"ALLIANCE_TAG={SeededSite.AllianceTag}",
            $"KINGDOM_ID={SeededSite.KingdomId}",
            $"BOARD_SLUG={SeededSite.BoardSlug}",
            $"GIFT_CODE={SeededSite.GiftCodeText}",
            // The test site's own owner password (a test fixture, Kingshot-Utils.Tests/Admin/AdminSession.cs), for the owner checks.
            $"OWNER_PASSWORD={Kingshot_Utils.Tests.Admin.AdminSession.OwnerPassword}",
        };
        await File.WriteAllLinesAsync(Path.Combine(folder, "ready.env"), lines);
        Console.WriteLine($"Phone checks host serving {address}");

        var stop = Path.Combine(folder, "stop");
        var deadline = DateTime.UtcNow.AddMinutes(minutes);
        var lastLease = DateTime.UtcNow;
        while (!File.Exists(stop) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(1000);
            if (DateTime.UtcNow - lastLease > TimeSpan.FromSeconds(20))
            {
                // A slow moment of the database must not end the host (and every check after it): say so and try again.
                try
                {
                    await runs.ExtendLeaseAsync(seeded.ClaimRunId, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Keeping the seeded claim run's lease failed ({ex.GetType().Name}: {ex.Message}); trying again.");
                }

                lastLease = DateTime.UtcNow;
            }
        }
    }
}

/// <summary>Runs <see cref="PhoneChecksHost"/> only when <see cref="PhoneChecksHost.FolderVariable"/> is set.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PhoneChecksHostFactAttribute : FactAttribute
{
    public PhoneChecksHostFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(PhoneChecksHost.FolderVariable)))
            Skip =
                $"Serves the site for the phone checks only when {PhoneChecksHost.FolderVariable} is set (see docs/testing/phone-checks.md).";
    }
}

/// <summary>The GET helpers a phone's browser starts each check from (see <see cref="PhoneChecksHost"/>).</summary>
internal sealed class PhoneHelpers : IStartupFilter
{
    /// <summary>The settings as seeded (with the raised visitor limits), which <c>/__phone/reset</c> restores.</summary>
    public static SiteSettings? Seeded { get; set; }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            app.Map("/__phone/start", b => b.Run(StartAsync));
            app.Map("/__phone/settings", b => b.Run(SettingsAsync));
            app.Map("/__phone/setting", b => b.Run(CatalogSettingAsync));
            app.Map("/__phone/reset", b => b.Run(ResetAsync));
            next(app);
        };

    private static async Task StartAsync(HttpContext ctx)
    {
        // app.Map made "/__phone/start" the path base, and the sign-in cookies take their path from it: the browser would then
        // send them to this helper only. The site's cookies belong to the whole site.
        ctx.Request.PathBase = PathString.Empty;
        var who = ctx.Request.Query["as"].ToString();
        var lang = ctx.Request.Query["lang"].ToString() is "ar" ? "ar" : "en";
        var to = ctx.Request.Query["to"].ToString();
        if (string.IsNullOrEmpty(to) || !to.StartsWith('/') || to.StartsWith("//", StringComparison.Ordinal))
            to = "/";

        // A clean visitor: every cookie the browser holds for the site goes (the last kingdom, hidden notices, sign-ins).
        foreach (var name in ctx.Request.Cookies.Keys)
            ctx.Response.Cookies.Delete(name, new CookieOptions { Path = "/" });
        await ctx.SignOutAsync(AuthSchemes.User);
        await ctx.SignOutAsync(AuthSchemes.Admin);
        ctx.Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(lang)),
            new CookieOptions
            {
                Path = "/",
                Expires = DateTimeOffset.UtcNow.AddDays(1),
                IsEssential = true,
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
            }
        );

        ExternalIdentity? identity = who switch
        {
            "user" => SeededSite.UserIdentity,
            "fresh" => new ExternalIdentity("Google", "phone-" + Guid.NewGuid().ToString("N"), "Phone Visitor", null, false, null),
            _ => null,
        };
        if (identity is not null)
        {
            var outcome = await ctx.RequestServices.GetRequiredService<AccountService>().SignInExternalAsync(identity);
            var user = outcome switch
            {
                SignInOutcome.SignedIn s => s.User,
                SignInOutcome.Created c => c.User,
                _ => null,
            };
            if (user is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status409Conflict;
                await ctx.Response.WriteAsync($"could not sign in as {who}");
                return;
            }

            await UserSignIn.SignInAsync(ctx, user, ctx.RequestServices.GetRequiredService<TimeProvider>());
        }

        ctx.Response.Redirect(to);
    }

    /// <summary>Sets each query value on the site settings by property name (an empty value means null), e.g. <c>?HomeKingdomId=</c>.</summary>
    private static async Task SettingsAsync(HttpContext ctx)
    {
        var service = ctx.RequestServices.GetRequiredService<ISiteSettingsService>();
        var current = await service.GetAsync();
        var copy = (SiteSettings)typeof(SiteSettings).GetMethod("<Clone>$")!.Invoke(current, null)!;
        foreach (var (name, values) in ctx.Request.Query)
        {
            var property = typeof(SiteSettings).GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property is null || !property.CanWrite)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsync($"no setting {name}");
                return;
            }

            var raw = values.ToString();
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            object? value =
                raw.Length == 0 && (Nullable.GetUnderlyingType(property.PropertyType) is not null || !type.IsValueType) ? null
                : type.IsEnum ? Enum.Parse(type, raw, ignoreCase: true)
                : Convert.ChangeType(raw, type, CultureInfo.InvariantCulture);
            property.SetValue(copy, value);
        }

        await service.SaveAsync(copy);
        await ctx.Response.WriteAsync("settings saved");
    }

    /// <summary>The catalog settings a check changed, which <c>/__phone/reset</c> puts back to their defaults.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Touched = new();

    /// <summary>Sets one catalog setting (Admin, All settings): <c>?key=featureuse.enabled&amp;value=false</c>, the value as JSON.</summary>
    private static async Task CatalogSettingAsync(HttpContext ctx)
    {
        var key = ctx.Request.Query["key"].ToString();
        var value = ctx.Request.Query["value"].ToString();
        var result = await ctx.RequestServices.GetRequiredService<Kingshot_Utils.Settings.ISettings>().SetAsync(key, value, "phone-checks");
        if (!result.Ok)
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            await ctx.Response.WriteAsync($"{key}: {result.ErrorKey}");
            return;
        }

        Touched[key] = 0;
        await ctx.Response.WriteAsync("setting saved");
    }

    private static async Task ResetAsync(HttpContext ctx)
    {
        if (Seeded is { } seeded)
            await ctx.RequestServices.GetRequiredService<ISiteSettingsService>().SaveAsync(seeded);
        var catalog = ctx.RequestServices.GetRequiredService<Kingshot_Utils.Settings.ISettings>();
        foreach (var key in Touched.Keys)
            await catalog.ResetAsync(key, "phone-checks");
        Touched.Clear();
        await ctx.Response.WriteAsync("settings reset");
    }
}
