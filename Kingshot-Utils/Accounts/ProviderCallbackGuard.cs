using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;

namespace Kingshot_Utils.Accounts;

/// <summary>
/// Answers 404 on the callback path of a provider that is switched off. The OAuth handlers are always registered, so without
/// this a disabled provider would still process a request that reached its callback path. Runs before authentication.
/// </summary>
public sealed class ProviderCallbackGuard(RequestDelegate next, AuthProviderStore store)
{
    /// <summary>The handler's callback path for a provider, e.g. <c>/signin-google</c>.</summary>
    public static PathString CallbackPath(string provider) => new("/signin-" + provider.ToLowerInvariant());

    public Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        foreach (var provider in AuthProviders.All)
        {
            if (path.Equals(CallbackPath(provider), StringComparison.OrdinalIgnoreCase) && !store.IsEnabled(provider))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }
        }

        return next(context);
    }
}

/// <summary>Sends a cancelled or failed provider round-trip back to the sign-in page with a code it shows as a friendly message.</summary>
public static class ProviderSignInEvents
{
    public static void Attach(OAuthOptions options)
    {
        options.Events.OnAccessDenied = ctx => Redirect(ctx, "denied");
        options.Events.OnRemoteFailure = ctx =>
        {
            ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ProviderSignInEvents))
                .LogWarning("Sign-in with {Scheme} failed ({Error}).", ctx.Scheme.Name, ctx.Failure?.GetType().Name ?? "unknown");
            return Redirect(ctx, "failed");
        };
    }

    private static Task Redirect(HandleRequestContext<RemoteAuthenticationOptions> ctx, string code)
    {
        ctx.Response.Redirect($"{ctx.Request.PathBase}/signin?error={code}");
        ctx.HandleResponse();
        return Task.CompletedTask;
    }
}
