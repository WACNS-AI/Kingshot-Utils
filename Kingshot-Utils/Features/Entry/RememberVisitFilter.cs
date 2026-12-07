using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Kingshot_Utils.Features.Entry;

/// <summary>A page model that says which kingdom (and alliance) it showed, so <see cref="RememberVisitFilter"/> can remember it.</summary>
public interface IRememberVisit
{
    /// <summary>The kingdom shown, or null when the page showed no data (invalid number, not found, quota-out without a copy).</summary>
    int? RememberKid { get; }

    /// <summary>The alliance shown, when the page is an alliance page that found it.</summary>
    (int Kid, string Tag)? RememberAlliance { get; }
}

/// <summary>
/// Writes <c>kc_last</c> when an action renders data: status 200 with a view whose model says what it showed. Not for a not-found
/// page, a gate page or a redirect, and never for bots. Used as <c>[ServiceFilter(typeof(RememberVisitFilter))]</c>.
/// </summary>
public sealed class RememberVisitFilter(IEntryContext entry, ISiteSettingsService settings) : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var http = context.HttpContext;
        if (
            context.Result is ViewResult { Model: IRememberVisit { RememberKid: { } kid } visit }
            && http.Response.StatusCode == StatusCodes.Status200OK
            && HttpMethods.IsGet(http.Request.Method)
            && !EntryBots.IsBot(http)
            && (await settings.GetAsync(http.RequestAborted)).RecallEnabled
        )
        {
            entry.Remember(http, kid, visit.RememberAlliance);
        }

        await next();
    }
}
