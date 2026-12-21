using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhotoDrop.Api.Security;
using PhotoDrop.Core.Storage;

namespace PhotoDrop.Api.Controllers;

/// <summary>Organizer endpoints: signed-in user without <c>photo-drop</c> in <c>deniedModules</c>; nothing is cached.</summary>
[ApiController]
[Authorize(Policy = PhotoDropPolicies.Module)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public abstract class PhotoDropControllerBase : ControllerBase
{
    protected Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                                        ?? throw new InvalidOperationException("Missing user id claim."));

    /// <summary>A private picture from the cloud streamed through: no cache at all, so a closed or deleted photo is never shown again.</summary>
    protected async Task<IActionResult> PictureAsync(Task<StorageContent?> content)
    {
        var picture = await content;
        if (picture is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";
        Response.RegisterForDisposeAsync(picture);
        return File(picture.Content, SafeImageType(picture.ContentType));
    }

    /// <summary>
    /// The type comes from the cloud. Only raster images are served as such: anything else (HTML, SVG) would run as a
    /// page of our origin when opened directly, so it goes out as a download.
    /// </summary>
    internal static string SafeImageType(string? contentType) =>
        contentType?.Split(';')[0].Trim().ToLowerInvariant() is
            "image/jpeg" or "image/png" or "image/webp" or "image/gif" or "image/heic" or "image/heif" or "image/avif"
            ? contentType.Split(';')[0].Trim().ToLowerInvariant()
            : "application/octet-stream";
}
