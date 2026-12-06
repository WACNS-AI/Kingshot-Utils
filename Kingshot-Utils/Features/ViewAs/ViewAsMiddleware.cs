using Microsoft.AspNetCore.Mvc.Controllers;

namespace Kingshot_Utils.Features.ViewAs;

/// <summary>
/// The one place the visitor is swapped. Runs after authentication (and the Admin-cookie merge) and before authorization. With a
/// valid view-as session it makes <c>HttpContext.User</c> the target's principal, so every feature that reads the signed-in user
/// (the layout, account pages, claims, gift codes) sees the target without any change of its own; then it refuses what the
/// <see cref="ViewAsPolicy"/> does not allow and audits the rest. Without the cookie it is a cookie-name check and nothing else.
/// </summary>
public sealed class ViewAsMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        // A re-run of the request (status page, error page) keeps the swap it already did.
        if (ViewAsState.Of(context) is { } existing)
        {
            context.User = existing.Principal;
            await next(context);
            return;
        }

        var cookies = context.Request.Cookies;
        if (!cookies.ContainsKey(ViewAsTicket.CookieName) && !cookies.ContainsKey(ViewAsTicket.EndedCookieName))
        {
            await next(context);
            return;
        }

        ViewAsService.TakeEndedNotice(context);
        var service = context.RequestServices.GetRequiredService<ViewAsService>();
        if (await service.ResolveAsync(context, context.RequestAborted) is not { } state)
        {
            await next(context);
            return;
        }

        context.Items[ViewAsState.ItemKey] = state;
        context.User = state.Principal;

        var endpoint = context.GetEndpoint();
        var isPage = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>() is not null;
        var verdict = ViewAsPolicy.Check(context.Request.Method, context.Request.Path.Value, endpoint, state.Session.Mode);
        if (verdict != ViewAsBlock.None)
        {
            context.Items[ViewAsState.BlockItemKey] = verdict;
            await service.AuditRequestAsync(context, state, "viewas.blocked", verdict.ToString().ToLowerInvariant());
            context.Response.StatusCode = StatusCodes.Status403Forbidden; // bodiless: the status-page re-run renders the explanation
            return;
        }

        if (isPage)
        {
            // The target's pages must not outlive the view in the owner's browser or a proxy.
            context.Response.Headers.CacheControl = "private, no-store";
            await service.AuditRequestAsync(
                context,
                state,
                state.Session.Mode == ViewAsMode.Full && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)
                    ? "viewas.write" // acted as the user
                    : "viewas.page"
            );
        }

        await next(context);
    }
}

/// <summary>
/// After authorization: an endpoint that names a scheme (<c>[Authorize(AuthenticationSchemes = "User")]</c>) made the authorization
/// middleware authenticate the owner's own cookie again and put the owner back into <c>HttpContext.User</c>. This puts the target back.
/// </summary>
public sealed class ViewAsReassertMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (ViewAsState.Of(context) is { } state)
            context.User = state.Principal;
        return next(context);
    }
}
