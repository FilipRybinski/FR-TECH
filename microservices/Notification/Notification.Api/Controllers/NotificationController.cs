using Shared.Infrastructure.Documentation;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Notification.Application.Commands;
using Notification.Application.Mapping;
using Notification.Application.Queries;
using Notification.Application.Requests;
using Notification.Core.Configuration;
using Notification.Core.DTO;
using Notification.Core.Enums;
using Shared.Core.Abstractions;
using Shared.Core.Policies;

namespace Notification.Api.Controllers;

/// <summary>
/// The notification bell (BACKEND-FR-TECH § 3). Live updates: SSE stream <c>/Notification/hub</c>.
/// Everything except <c>GET public</c> is personal and must never be cached.
/// </summary>
// SSE events (Notification/hub): documented here so the frontend generates their schemas.
[OpenApiSchema(typeof(Notification.Core.DTO.NotificationStateChangedDto))]
[OpenApiSchema(typeof(Notification.Core.DTO.NotificationWithdrawnDto))]
[ApiController]
[Route("[controller]")]
[Authorize(Policy = AuthPolicies.External)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class NotificationController(
    IQueryHandler<GetPublicNotifications, IReadOnlyList<NotificationDto>> getPublicHandler,
    IQueryHandler<GetNotifications, NotificationPageDto> getNotificationsHandler,
    IQueryHandler<GetInbox, NotificationPageDto> getInboxHandler,
    IQueryHandler<GetUnreadCount, UnreadCountDto> getUnreadCountHandler,
    ICommandHandler<MarkAsRead> markAsReadHandler,
    ICommandHandler<MarkAllAsRead> markAllAsReadHandler,
    ICommandHandler<DeleteNotification> deleteHandler,
    ICommandHandler<RestoreNotification> restoreOneHandler,
    IQueryHandler<DeleteAllNotifications, DeletedIdsDto> deleteAllHandler,
    IQueryHandler<RestoreNotifications, RestoredIdsDto> restoreHandler,
    IQueryHandler<CreateAnnouncement, NotificationDto?> createAnnouncementHandler,
    IQueryHandler<SendDirectNotification, NotificationDto?> sendDirectHandler,
    IQueryHandler<SendDirectBatch, DirectBatchResultDto> sendDirectBatchHandler,
    IQueryHandler<GetSentNotifications, SentPageDto> getSentHandler,
    ICommandHandler<WithdrawAnnouncement> withdrawHandler,
    IOptions<NotificationConfiguration> options) : ControllerBase
{
    /// <summary>
    /// Public notifications for guests. Only the gateway caches them (<c>s-maxage</c>; it evicts the route
    /// when an announcement is published or withdrawn); the browser must ask again every time
    /// (<c>max-age=0</c>), otherwise reopening the bell after a live SSE event would bring back
    /// the list from before it and the badge would not match the list.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("public")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.Any, NoStore = false)]
    public async Task<ActionResult<IReadOnlyList<NotificationDto>>> GetPublic(CancellationToken cancellationToken)
    {
        var result = await getPublicHandler.HandleAsync(new GetPublicNotifications(), cancellationToken);
        Response.Headers[HeaderNames.CacheControl] =
            $"public, max-age=0, s-maxage={(int)options.Value.PublicFeedMaxAge.TotalSeconds}";
        return Ok(result);
    }

    /// <summary>Public and personal notifications of the signed-in user, newest first.</summary>
    /// <param name="filter">all | updates | messages</param>
    /// <param name="cursor"><c>nextCursor</c> of the previous page.</param>
    /// <param name="limit">Page size (default 20, at most 50).</param>
    [HttpGet]
    public async Task<ActionResult<NotificationPageDto>> Get(
        [FromQuery] string? filter, [FromQuery] string? cursor, [FromQuery] int? limit,
        CancellationToken cancellationToken) =>
        Ok(await getNotificationsHandler.HandleAsync(
            new GetNotifications(UserId, ParseFilter(filter), cursor, limit), cancellationToken));

    /// <summary>
    /// The inbox page: the same notifications as the bell (updates, announcements and administrator messages),
    /// newest first, so the unread ones are exactly what the bell's counter counts. Read state is shared with the bell;
    /// mark one read with <c>POST {id}/read</c>.
    /// </summary>
    /// <param name="status">all (default) | unread</param>
    /// <param name="cursor"><c>nextCursor</c> of the previous page.</param>
    /// <param name="limit">Page size (default 20, at most 50).</param>
    [HttpGet("inbox")]
    public async Task<ActionResult<NotificationPageDto>> GetInbox(
        [FromQuery] string? status, [FromQuery] string? cursor, [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        var unreadOnly = NotificationMapping.ParseInboxUnreadOnly(status)
                         ?? throw new Notification.Core.Exceptions.InvalidInboxStatusException(status!);
        return Ok(await getInboxHandler.HandleAsync(new GetInbox(UserId, unreadOnly, cursor, limit), cancellationToken));
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<UnreadCountDto>> GetUnreadCount(CancellationToken cancellationToken) =>
        Ok(await getUnreadCountHandler.HandleAsync(new GetUnreadCount(UserId), cancellationToken));

    [HttpPost("{id:guid}/read")]
    public async Task<ActionResult> MarkAsRead(Guid id, CancellationToken cancellationToken)
    {
        await markAsReadHandler.HandleAsync(new MarkAsRead(UserId, id), cancellationToken);
        return NoContent();
    }

    /// <param name="filter">all | updates | messages: the tab the user is on.</param>
    [HttpPost("read-all")]
    public async Task<ActionResult> MarkAllAsRead([FromQuery] string? filter, CancellationToken cancellationToken)
    {
        await markAllAsReadHandler.HandleAsync(new MarkAllAsRead(UserId, ParseFilter(filter)), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Hides one notification for the signed-in user only (the trash icon of the inbox and the bell). 204, also when
    /// it was already deleted; 404 <c>NOT_FOUND</c> for an id that is missing or not meant for the user (the same answer,
    /// nothing changes). Undo with <c>POST {id}/restore</c>.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await deleteHandler.HandleAsync(new DeleteNotification(UserId, id), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// "Cofnij" after <c>DELETE {id}</c>: shows the notification again. 204, also when it was not deleted; 404
    /// <c>NOT_FOUND</c> for an id that is missing, not meant for the user, withdrawn or expired.
    /// </summary>
    [HttpPost("{id:guid}/restore")]
    public async Task<ActionResult> RestoreOne(Guid id, CancellationToken cancellationToken)
    {
        await restoreOneHandler.HandleAsync(new RestoreNotification(UserId, id), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// "Usuń wszystkie" of the bell: hides the newest notifications of the tab for the signed-in user, at most 500 per call
    /// (call again for more). Returns the ids this call really hid, which "Cofnij" can send back in one request.
    /// </summary>
    /// <param name="filter">all | updates | messages: the tab the user is on.</param>
    [HttpDelete]
    public async Task<ActionResult<DeletedIdsDto>> DeleteAll([FromQuery] string? filter, CancellationToken cancellationToken) =>
        Ok(await deleteAllHandler.HandleAsync(new DeleteAllNotifications(UserId, ParseFilter(filter)), cancellationToken));

    /// <summary>
    /// "Cofnij" after <c>DELETE</c> of many: brings back up to 500 ids (400 <c>TOO_MANY_ITEMS</c> above that). The answer is the
    /// list of ids that were hidden and are visible again. Foreign, missing, withdrawn, expired or already visible
    /// ids are left out without an error.
    /// </summary>
    [HttpPost("restore")]
    public async Task<ActionResult<RestoredIdsDto>> Restore(RestoreNotificationsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await restoreHandler.HandleAsync(new RestoreNotifications(UserId, request.Ids), cancellationToken));

    /// <summary>Public notification for everybody (admin).</summary>
    [Authorize(Policy = AuthPolicies.Admin)]
    [HttpPost("announcements")]
    public async Task<ActionResult<NotificationDto>> CreateAnnouncement(CreateAnnouncementRequest request,
        CancellationToken cancellationToken)
    {
        var type = request.Type.Trim().Equals("update", StringComparison.OrdinalIgnoreCase)
            ? NotificationType.Update
            : NotificationType.Admin;
        var result = await createAnnouncementHandler.HandleAsync(
            new CreateAnnouncement(type, request.Title, request.Text, request.Link, request.ExpiresAt, UserId),
            cancellationToken);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    /// <summary>Personal notification from the administrator to one user (admin).</summary>
    [Authorize(Policy = AuthPolicies.Admin)]
    [HttpPost("direct")]
    public async Task<ActionResult<NotificationDto>> SendDirect(SendDirectNotificationRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sendDirectHandler.HandleAsync(
            new SendDirectNotification(request.RecipientId, request.Title, request.Text, request.Link, request.SendEmail, UserId),
            cancellationToken);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    /// <summary>
    /// Admin wizard, "Wybrani użytkownicy": one message to 1–500 users. 201 with the recipients reached and those not found
    /// (<c>RECIPIENT_NOT_FOUND</c>); the send is in "Wysłane".
    /// </summary>
    [Authorize(Policy = AuthPolicies.Admin)]
    [HttpPost("direct/batch")]
    public async Task<ActionResult<DirectBatchResultDto>> SendDirectBatch(SendDirectBatchRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sendDirectBatchHandler.HandleAsync(
            new SendDirectBatch(UserId, request.RecipientIds, request.Title, request.Text, request.Link, request.SendEmail),
            cancellationToken);
        return StatusCode(StatusCodes.Status201Created, result);
    }

    /// <summary>"Wysłane" (admin): announcements, updates and sends to chosen users, newest first.</summary>
    /// <param name="type">update | admin | direct (default: all)</param>
    /// <param name="query">Part of the title.</param>
    /// <param name="cursor"><c>nextCursor</c> of the previous page.</param>
    /// <param name="limit">Default 20, at most 50.</param>
    [Authorize(Policy = AuthPolicies.Admin)]
    [HttpGet("admin/sent")]
    public async Task<ActionResult<SentPageDto>> GetSent([FromQuery] string? type, [FromQuery] string? query,
        [FromQuery] string? cursor, [FromQuery] int? limit, CancellationToken cancellationToken) =>
        Ok(await getSentHandler.HandleAsync(new GetSentNotifications(type, query, cursor, limit), cancellationToken));

    /// <summary>
    /// "Wycofaj" (admin): hides a public announcement or update from everybody; SSE <c>notificationWithdrawn</c>.
    /// 204, idempotent; 404 <c>NOT_FOUND</c> for a personal notification.
    /// </summary>
    [Authorize(Policy = AuthPolicies.Admin)]
    [HttpDelete("announcements/{id:guid}")]
    public async Task<ActionResult> WithdrawAnnouncement(Guid id, CancellationToken cancellationToken)
    {
        await withdrawHandler.HandleAsync(new WithdrawAnnouncement(id), cancellationToken);
        return NoContent();
    }


    /// <summary>The policy has authenticated the session cookie, so the id claim is there.</summary>
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                                      ?? throw new InvalidOperationException("Missing user id claim."));

    private static NotificationFilter ParseFilter(string? filter) =>
        NotificationMapping.ParseFilter(filter) ?? throw new Notification.Core.Exceptions.InvalidFilterException(filter!);
}
