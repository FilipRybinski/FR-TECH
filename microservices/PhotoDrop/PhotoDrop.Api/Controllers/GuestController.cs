using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using PhotoDrop.Api.Security;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Storage;
using Shared.Core.Abstractions;

namespace PhotoDrop.Api.Controllers;

/// <summary>
/// Guest page <c>/e/{code}</c> (§ 4.4): anonymous, rate limited per IP and per event, no cookies. The device id is a random
/// value kept by the guest's browser; it only groups uploads for the per-person limit.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("PhotoDrop/e/{code}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GuestController : ControllerBase
{
    private string ClientKey => PhotoDropPolicies.ClientKey(HttpContext);

    [HttpGet]
    public async Task<ActionResult<GuestEventDto>> Get(string code, [FromServices] IQueryHandler<GetGuestEvent, GuestEventDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetGuestEvent(code, ClientKey), cancellationToken));

    [HttpGet("cover")]
    public async Task<IActionResult> Cover(string code, [FromServices] IQueryHandler<GetGuestCover, StorageContent?> handler,
        CancellationToken cancellationToken)
    {
        var cover = await handler.HandleAsync(new GetGuestCover(code, ClientKey), cancellationToken);
        if (cover is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "public, max-age=300";
        Response.RegisterForDisposeAsync(cover);
        // The organizer controls the file in their cloud: never serve it as anything but an image.
        return File(cover.Content, PhotoDropControllerBase.SafeImageType(cover.ContentType));
    }

    /// <summary>5 wrong PINs per device and IP, or 30 per IP for the event, lock it for 15 minutes (429 with <c>Retry-After</c>).</summary>
    [HttpPost("pin")]
    public async Task<ActionResult<PinTokenDto>> Pin(string code, [FromBody] VerifyPinRequest request,
        [FromServices] IQueryHandler<VerifyPin, PinTokenDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new VerifyPin(code, ClientKey, request.Pin, request.DeviceId), cancellationToken));

    [HttpGet("devices/{deviceId:guid}")]
    public async Task<ActionResult<DeviceStatusDto>> Device(string code, Guid deviceId,
        [FromServices] IQueryHandler<GetDeviceStatus, DeviceStatusDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetDeviceStatus(code, ClientKey, deviceId), cancellationToken));

    /// <summary>Checks type, size, limits and PIN, then opens the upload in the cloud (variant A: URL for the browser).</summary>
    [HttpPost("uploads")]
    public async Task<ActionResult<UploadStartDto>> Begin(string code, [FromBody] BeginUploadRequest request,
        [FromServices] IQueryHandler<BeginGuestUpload, UploadStartDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new BeginGuestUpload(code, ClientKey, request), cancellationToken));

    [HttpPost("uploads/{uploadId:guid}/complete")]
    public async Task<ActionResult<UploadCompletedDto>> Complete(string code, Guid uploadId, [FromBody] DeviceRequest request,
        [FromServices] IQueryHandler<CompleteGuestUpload, UploadCompletedDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new CompleteGuestUpload(code, ClientKey, uploadId, request.DeviceId), cancellationToken));

    [HttpPost("uploads/{uploadId:guid}/abort")]
    public async Task<IActionResult> Abort(string code, Guid uploadId, [FromBody] DeviceRequest request,
        [FromServices] ICommandHandler<AbortGuestUpload> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new AbortGuestUpload(code, ClientKey, uploadId, request.DeviceId), cancellationToken);
        return NoContent();
    }

    /// <summary>Variant B: one chunk (at most <c>ProxyChunkSize</c>) streamed to the cloud, never stored here.</summary>
    [HttpPut("uploads/{uploadId:guid}/chunks")]
    [RequestSizeLimit(64L * 1024 * 1024)]
    public async Task<ActionResult<UploadProgressDto>> Chunk(string code, Guid uploadId, [FromQuery] Guid deviceId, [FromQuery] long offset,
        [FromServices] IQueryHandler<UploadGuestChunk, UploadProgressDto> handler, [FromServices] IOptions<PhotoDropConfiguration> options,
        CancellationToken cancellationToken)
    {
        var length = Request.ContentLength ?? 0;
        if (length <= 0 || length > options.Value.Limits.ProxyChunkSize || offset < 0)
        {
            return BadRequest();
        }

        return Ok(await handler.HandleAsync(new UploadGuestChunk(code, ClientKey, uploadId, deviceId, offset, Request.Body, length),
            cancellationToken));
    }

    /// <summary>Resuming after a lost connection: how many bytes the cloud already has.</summary>
    [HttpGet("uploads/{uploadId:guid}/progress")]
    public async Task<ActionResult<UploadProgressDto>> Progress(string code, Guid uploadId, [FromQuery] Guid deviceId,
        [FromServices] IQueryHandler<GetGuestUploadProgress, UploadProgressDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetGuestUploadProgress(code, ClientKey, uploadId, deviceId), cancellationToken));
}
