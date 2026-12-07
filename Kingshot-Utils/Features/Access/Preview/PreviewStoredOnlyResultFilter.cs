using Kingshot_Utils.MightPulse;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Kingshot_Utils.Features.Access.Preview;

/// <summary>
/// View rendering runs after the action filter's <see cref="StoredOnly"/> scope has ended, and a view or view component can ask
/// for data. For a preview request this keeps the scope open around the result, so nothing in the page can start a fetch.
/// </summary>
public sealed class PreviewStoredOnlyResultFilter : IAsyncAlwaysRunResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (!PreviewMode.IsOn(context.HttpContext))
        {
            await next();
            return;
        }

        using (StoredOnly.Use())
        {
            await next();
        }
    }
}
