using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Images;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;

namespace Kingshot_Utils.Features.Images.Controllers;

/// <summary>Serves game images from our own database (see <see cref="ImageStore"/>).</summary>
[EnableRateLimiting(LiveApiRateLimiting.ImagesPolicyName)]
public sealed class ImagesController(ImageStore images) : Controller
{
    [HttpGet("/img/{hash}")]
    public async Task<IActionResult> Get(string hash, CancellationToken ct)
    {
        if (!ImageStore.IsHash(hash))
            return NotFound();
        var etag = Request.Headers.IfNoneMatch.ToString();
        var image = await images.GetAsync(hash, ct);
        if (image is null)
            return NotFound();

        var tag = new EntityTagHeaderValue($"\"{hash[..12]}-{image.FetchedUtc.UtcTicks:x}\"");
        Response.Headers.ETag = tag.ToString();
        Response.Headers.CacheControl = "public, max-age=604800";
        Response.Headers.XContentTypeOptions = "nosniff";
        if (etag.Contains(tag.Tag.ToString(), StringComparison.Ordinal))
            return StatusCode(StatusCodes.Status304NotModified);
        return File(image.Bytes, image.ContentType);
    }
}
