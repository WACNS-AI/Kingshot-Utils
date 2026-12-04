using System.Security.Claims;
using Kingshot_Utils.Features.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Test-only endpoints that stand in for the OAuth round-trip. Lives in the test project so nothing like it exists in the app.
/// <c>POST /__test/signin</c> signs a user into the site cookie; <c>POST /__test/external</c> plants the temporary external
/// cookie a provider handler would have written, so <c>/signin/callback</c> can be exercised without a provider.
/// Register with <see cref="UseTestSignIn"/> before the factory's host is first used.
/// </summary>
public sealed class TestSignInStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            app.Map("/__test/signin", b => b.Run(SignInAsync));
            app.Map("/__test/external", b => b.Run(ExternalAsync));
            next(app);
        };

    private static ExternalIdentity IdentityFrom(IFormCollection form) =>
        new(
            form["provider"].ToString(),
            form["key"].ToString(),
            NullIfEmpty(form["name"]),
            NullIfEmpty(form["email"]),
            form["verified"] == "true",
            NullIfEmpty(form["avatar"])
        );

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    private static async Task SignInAsync(HttpContext ctx)
    {
        var form = await ctx.Request.ReadFormAsync();
        var outcome = await ctx.RequestServices.GetRequiredService<AccountService>().SignInExternalAsync(IdentityFrom(form));
        var user = outcome switch
        {
            SignInOutcome.SignedIn s => s.User,
            SignInOutcome.Created c => c.User,
            _ => null,
        };
        if (user is null)
        {
            ctx.Response.StatusCode = StatusCodes.Status409Conflict;
            return;
        }

        await UserSignIn.SignInAsync(ctx, user, ctx.RequestServices.GetRequiredService<TimeProvider>());
        await ctx.Response.WriteAsync(user.Id.ToString());
    }

    private static async Task ExternalAsync(HttpContext ctx)
    {
        var form = await ctx.Request.ReadFormAsync();
        var id = IdentityFrom(form);

        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, id.ProviderKey) };
        if (id.DisplayName is not null)
            claims.Add(new Claim(ClaimTypes.Name, id.DisplayName));
        if (id.Email is not null)
            claims.Add(new Claim(ClaimTypes.Email, id.Email));
        if (id.EmailVerified)
        {
            claims.Add(id.Provider == "Discord" ? new Claim("urn:discord:verified", "true") : new Claim("email_verified", "true"));
        }

        if (id.AvatarUrl is not null)
            claims.Add(new Claim("picture", id.AvatarUrl));

        var props = new AuthenticationProperties();
        props.Items["provider"] = id.Provider;
        if (NullIfEmpty(form["returnUrl"]) is { } returnUrl)
            props.Items["returnUrl"] = returnUrl;
        if (NullIfEmpty(form["link"]) is { } link)
            props.Items["link"] = link;

        await ctx.SignInAsync(AuthSchemes.External, new ClaimsPrincipal(new ClaimsIdentity(claims, "test")), props);
    }

    public static SiteFactory UseTestSignIn(SiteFactory factory) =>
        factory.ConfigureTestServices(s => s.AddTransient<IStartupFilter, TestSignInStartupFilter>());
}
