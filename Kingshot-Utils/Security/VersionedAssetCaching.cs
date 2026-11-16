using Microsoft.AspNetCore.StaticAssets;

namespace Kingshot_Utils.Security;

/// <summary>
/// Cache-busting for our own files. Pages link every file in wwwroot with <c>asp-append-version</c>, which adds
/// <c>?v=&lt;hash of the file's contents&gt;</c>: a changed file gets a new URL on the next page load, so the old copy is
/// never served again. Because that URL can only ever mean those exact bytes, a request that carries <c>v</c> is cached
/// for a year without re-checking. A request without <c>v</c> (a bookmarked file, a crawler) keeps the default short
/// cache, so nothing can get stuck.
/// </summary>
public static class VersionedAssetCaching
{
    public const string Immutable = "public, max-age=31536000, immutable";

    public static IApplicationBuilder UseVersionedAssetCaching(this IApplicationBuilder app) =>
        app.Use(
            (context, next) =>
            {
                if (
                    context.Request.Query.ContainsKey("v")
                    && context.GetEndpoint()?.Metadata.GetMetadata<StaticAssetDescriptor>() is not null
                )
                {
                    context.Response.OnStarting(() =>
                    {
                        if (context.Response.StatusCode == StatusCodes.Status200OK)
                            context.Response.Headers.CacheControl = Immutable;
                        return Task.CompletedTask;
                    });
                }

                return next(context);
            }
        );
}
