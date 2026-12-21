using Microsoft.AspNetCore.Mvc;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.Services;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.DTO;
using PhotoDrop.Core.Storage;
using Shared.Core.Abstractions;

namespace PhotoDrop.Api.Controllers;

/// <summary>Organizer's collections (§ 4.5): list, wizard result, edit, life cycle, cover, uploads, stats, dashboard tile.</summary>
[Route("PhotoDrop")]
public sealed class EventsController : PhotoDropControllerBase
{
    /// <param name="status">all (default) | active | ended (closed and archived); closed and archived are still accepted</param>
    /// <param name="q">Part of the name.</param>
    [HttpGet("events")]
    public async Task<ActionResult<PhotoEventPageDto>> List([FromQuery] string? status, [FromQuery] string? q, [FromQuery] string? cursor,
        [FromQuery] int? limit, [FromServices] IQueryHandler<ListEvents, PhotoEventPageDto> handler, CancellationToken cancellationToken)
    {
        if (!EventListFilter.IsValid(status) || !EventCursors.IsValid(cursor))
        {
            return BadRequest();
        }

        return Ok(await handler.HandleAsync(new ListEvents(UserId, status, q, cursor, limit), cancellationToken));
    }

    /// <summary>"Utwórz zbiórkę": only with a wizard connection whose test passed (409 <c>CONNECTION_NOT_TESTED</c>).</summary>
    [HttpPost("events")]
    public async Task<ActionResult<PhotoEventDto>> Create([FromBody] CreatePhotoEventRequest request,
        [FromServices] IQueryHandler<CreateEvent, PhotoEventDto> handler, CancellationToken cancellationToken)
    {
        var created = await handler.HandleAsync(new CreateEvent(UserId, request), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpGet("events/{id:guid}")]
    public async Task<ActionResult<PhotoEventDto>> Get(Guid id, [FromServices] IQueryHandler<GetEvent, PhotoEventDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetEvent(UserId, id), cancellationToken));

    [HttpPut("events/{id:guid}")]
    public async Task<ActionResult<PhotoEventDto>> Update(Guid id, [FromBody] UpdatePhotoEventRequest request,
        [FromServices] IQueryHandler<UpdateEvent, PhotoEventDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new UpdateEvent(UserId, id, request), cancellationToken));

    /// <summary>Deletes the collection's data here; the folder and photos stay in the cloud. Idempotent.</summary>
    [HttpDelete("events/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromServices] ICommandHandler<DeleteEvent> handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new DeleteEvent(UserId, id), cancellationToken);
        return NoContent();
    }

    [HttpPost("events/{id:guid}/close")]
    public async Task<ActionResult<PhotoEventDto>> Close(Guid id, [FromBody] CloseEventRequest? request,
        [FromServices] IQueryHandler<CloseEvent, PhotoEventDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new CloseEvent(UserId, id, request?.Archive ?? false), cancellationToken));

    /// <summary>"Otwórz ponownie": a new tested connection is required, the old token is gone after closing.</summary>
    [HttpPost("events/{id:guid}/reopen")]
    public async Task<ActionResult<PhotoEventDto>> Reopen(Guid id, [FromBody] ReopenEventRequest request,
        [FromServices] IQueryHandler<ReopenEvent, PhotoEventDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ReopenEvent(UserId, id, request.PendingConnectionId, request.ClosesAt), cancellationToken));

    /// <summary>
    /// One e-mail to the owner 24 h before the end. 409 <c>END_REMINDER_UNAVAILABLE</c> when it cannot be turned on (not active,
    /// no end date in the future, already sent); turning it off is allowed except in the archive (409 <c>EVENT_ARCHIVED</c>) and changes nothing once the reminder was sent.
    /// </summary>
    [HttpPut("events/{id:guid}/end-reminder")]
    public async Task<ActionResult<PhotoEventDto>> SetEndReminder(Guid id, [FromBody] EndReminderRequest request,
        [FromServices] IQueryHandler<SetEndReminder, PhotoEventDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new SetEndReminder(UserId, id, request.Enabled), cancellationToken));

    [HttpPost("events/{id:guid}/archive")]
    public async Task<ActionResult<PhotoEventDto>> Archive(Guid id, [FromServices] IQueryHandler<ArchiveEvent, PhotoEventDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ArchiveEvent(UserId, id), cancellationToken));

    [HttpPost("events/{id:guid}/restore")]
    public async Task<ActionResult<PhotoEventDto>> Restore(Guid id, [FromServices] IQueryHandler<RestoreEvent, PhotoEventDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new RestoreEvent(UserId, id), cancellationToken));

    /// <summary>"Wygeneruj nowy link": the old QR code and link stop working at once.</summary>
    [HttpPost("events/{id:guid}/rotate-code")]
    public async Task<ActionResult<PhotoEventDto>> RotateCode(Guid id, [FromServices] IQueryHandler<RotateCode, PhotoEventDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new RotateCode(UserId, id), cancellationToken));

    /// <summary>"Połącz ponownie / zmień chmurę" of an active collection.</summary>
    [HttpPut("events/{id:guid}/storage")]
    public async Task<ActionResult<PhotoEventDto>> ReplaceStorage(Guid id, [FromBody] ReplaceStorageRequest request,
        [FromServices] IQueryHandler<ReplaceStorage, PhotoEventDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ReplaceStorage(UserId, id, request.PendingConnectionId), cancellationToken));

    [HttpPost("events/{id:guid}/storage/test")]
    public async Task<ActionResult<TestStartDto>> StartTest(Guid id, [FromBody] StartTestRequest? request,
        [FromServices] IQueryHandler<StartConnectionTest, TestStartDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new StartConnectionTest(UserId, TestTarget.Event, id, request?.Size), cancellationToken));

    [HttpPost("events/{id:guid}/storage/test/{testId:guid}/complete")]
    public async Task<ActionResult<TestResultDto>> CompleteTest(Guid id, Guid testId, [FromBody] CompleteTestRequest request,
        [FromServices] IQueryHandler<CompleteConnectionTest, TestResultDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new CompleteConnectionTest(UserId, TestTarget.Event, id, testId, request.BrowserOk, request.DurationMs),
            cancellationToken));

    [HttpPut("events/{id:guid}/storage/test/{testId:guid}/chunks")]
    [RequestSizeLimit(ConnectionTester.MaxTestSize + 1024)]
    public async Task<ActionResult<UploadProgressDto>> TestChunk(Guid id, Guid testId, [FromQuery] long offset,
        [FromServices] IQueryHandler<UploadTestChunk, UploadProgressDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new UploadTestChunk(UserId, TestTarget.Event, id, testId, offset, Request.Body,
            Request.ContentLength ?? 0), cancellationToken));

    /// <summary>Cover (JPG or PNG up to 5 MB, raw body): saved in the organizer's cloud, not here.</summary>
    [HttpPut("events/{id:guid}/cover")]
    [RequestSizeLimit(SetCoverHandler.MaxBytes + 1024)]
    public async Task<ActionResult<PhotoEventDto>> SetCover(Guid id, [FromServices] IQueryHandler<SetCover, PhotoEventDto> handler,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, cancellationToken);
        return Ok(await handler.HandleAsync(new SetCover(UserId, id, buffer.ToArray()), cancellationToken));
    }

    [HttpDelete("events/{id:guid}/cover")]
    public async Task<ActionResult<PhotoEventDto>> DeleteCover(Guid id, [FromServices] IQueryHandler<DeleteCover, PhotoEventDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new DeleteCover(UserId, id), cancellationToken));

    [HttpGet("events/{id:guid}/uploads")]
    public async Task<ActionResult<UploadPageDto>> Uploads(Guid id, [FromQuery] string? cursor, [FromQuery] int? limit,
        [FromServices] IQueryHandler<ListUploads, UploadPageDto> handler, CancellationToken cancellationToken) =>
        EventCursors.IsValid(cursor)
            ? Ok(await handler.HandleAsync(new ListUploads(UserId, id, cursor, limit), cancellationToken))
            : BadRequest();

    /// <summary>Thumbnail streamed from the cloud while the collection is active (404 otherwise).</summary>
    [HttpGet("events/{id:guid}/uploads/{uploadId:guid}/thumbnail")]
    public Task<IActionResult> Thumbnail(Guid id, Guid uploadId, [FromServices] IQueryHandler<GetThumbnail, StorageContent?> handler,
        CancellationToken cancellationToken) =>
        PictureAsync(handler.HandleAsync(new GetThumbnail(UserId, id, uploadId), cancellationToken));

    /// <summary>Larger picture (about 1600 px, never the original) for the viewer; same rules and 404 as the thumbnail.</summary>
    [HttpGet("events/{id:guid}/uploads/{uploadId:guid}/preview")]
    public Task<IActionResult> Preview(Guid id, Guid uploadId, [FromServices] IQueryHandler<GetPreview, StorageContent?> handler,
        CancellationToken cancellationToken) =>
        PictureAsync(handler.HandleAsync(new GetPreview(UserId, id, uploadId), cancellationToken));

    [HttpDelete("events/{id:guid}/uploads/{uploadId:guid}")]
    public async Task<IActionResult> DeleteUpload(Guid id, Guid uploadId, [FromServices] ICommandHandler<DeleteUpload> handler,
        CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new DeleteUpload(UserId, id, uploadId), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// "Usuń zdjęcia" (selection, up to 100 ids): 200 with a partial result <c>{ deleted, failed: [{ id, code }] }</c>, code
    /// <c>notFound</c> | <c>storageUnavailable</c> | <c>storageError</c>. 404 when the collection is not the user's, 409
    /// <c>INVALID_EVENT_STATE</c> when it is no longer active, 400 <c>VALIDATION_FAILED</c> (field <c>ids</c>) for a wrong list.
    /// </summary>
    [HttpPost("events/{id:guid}/uploads/delete")]
    public async Task<ActionResult<DeleteUploadsResultDto>> DeleteUploads(Guid id, [FromBody] DeleteUploadsRequest request,
        [FromServices] IQueryHandler<DeleteUploads, DeleteUploadsResultDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new DeleteUploads(UserId, id, request.Ids), cancellationToken));

    [HttpGet("events/{id:guid}/stats")]
    public async Task<ActionResult<EventFullStatsDto>> Stats(Guid id, [FromServices] IQueryHandler<GetEventStats, EventFullStatsDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetEventStats(UserId, id), cancellationToken));

    /// <summary>Data of the dashboard tile (§ 2.3).</summary>
    [HttpGet("summary")]
    public async Task<ActionResult<PhotoDropSummaryDto>> Summary([FromServices] IQueryHandler<GetSummary, PhotoDropSummaryDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetSummary(UserId), cancellationToken));
}
