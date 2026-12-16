using Microsoft.Extensions.Logging;
using Notification.Application.Abstractions;
using Notification.Application.Events;
using Notification.Application.Mapping;
using Notification.Application.Services;
using Notification.Core.DTO;
using Notification.Core.Entities;
using Notification.Core.Exceptions;
using Notification.Core.Repositories;
using Shared.Core.Abstractions;

namespace Notification.Application.Commands;

/// <summary>Personal notification of type <c>admin</c> (admin API or the <c>SendUserNotification</c> RabbitMQ command).</summary>
/// <param name="SenderId">The admin; null for system notifications from other services.</param>
/// <param name="Id">Given by a RabbitMQ sender for idempotency; null = new id.</param>
public sealed record SendDirectNotification(
    Guid RecipientId,
    string Title,
    string Text,
    string? Link,
    bool SendEmail,
    Guid? SenderId,
    Guid? Id = null,
    string? MessageKey = null,
    IReadOnlyDictionary<string, string>? MessageParameters = null) : IQuery<NotificationDto?>;

public sealed class SendDirectNotificationHandler(
    INotificationRepository repository,
    IIntegrationEventPublisher publisher,
    IUserDirectory userDirectory,
    NotificationEmailService emailService,
    TimeProvider timeProvider,
    ILogger<SendDirectNotificationHandler> logger) : IQueryHandler<SendDirectNotification, NotificationDto?>
{
    /// <returns>The notification, or null when one with the same id already exists.</returns>
    public async Task<NotificationDto?> HandleAsync(SendDirectNotification command, CancellationToken cancellationToken)
    {
        if (command.Id is { } id && await repository.ExistsAsync(id, cancellationToken))
        {
            logger.LogInformation("Notification {NotificationId} already exists, skipped", id);
            return null;
        }

        var recipient = await userDirectory.FindAsync(command.RecipientId, cancellationToken)
                        ?? throw new RecipientNotFoundException(command.RecipientId);

        // A known key is written in the recipient's language now; an unknown or missing one keeps the text of the sender.
        var (title, text) = command.MessageKey is { } key
                            && MessageTemplates.TryRender(key, command.MessageParameters, recipient.Language) is { } rendered
            ? rendered
            : (command.Title, command.Text);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        // A message written by an administrator is a send of one in the "Wysłane" history; system notifications are not.
        var batch = command.SenderId is { } adminId
            ? new NotificationBatch(Guid.CreateVersion7(), title, now, adminId,
                await userDirectory.TryGetAuthorEmailAsync(adminId, logger, cancellationToken), total: 1, sent: 1, failed: 0)
            : null;
        var notification = NotificationItem.CreateDirect(recipient.Id, title, text, command.Link,
            command.SenderId, now, command.Id, batch?.Id, batch?.CreatedByEmail);
        var dto = notification.ToDto();

        repository.Add(notification);
        if (batch is not null)
        {
            repository.AddBatch(batch);
        }

        await publisher.PublishAsync(new NotificationPublished(notification.ToView(), recipient.Id), cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);

        if (command.SendEmail
            // Written by an administrator to this one person: the 15-minute interval is for automatic mail, not for this.
            && await emailService.TrySendAsync(recipient, notification.ToView(), cancellationToken,
                bypassInterval: command.SenderId is not null)
            && batch is not null)
        {
            await repository.SetBatchEmailedAsync(batch.Id, 1, cancellationToken);
        }

        return dto;
    }
}
