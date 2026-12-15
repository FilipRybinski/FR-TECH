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

/// <summary>
/// The admin wizard ("Nowa wiadomość" → chosen users): one personal notification per recipient, saved together with the
/// batch row in one transaction. Unknown recipients are reported, not fatal; e-mails go out after the save.
/// </summary>
public sealed record SendDirectBatch(Guid SenderId, IReadOnlyList<Guid> RecipientIds, string Title, string Text, string? Link,
    bool SendEmail) : IQuery<DirectBatchResultDto>;

public sealed class SendDirectBatchHandler(
    INotificationRepository repository,
    IIntegrationEventPublisher publisher,
    IUserDirectory userDirectory,
    NotificationEmailService emailService,
    TimeProvider timeProvider,
    ILogger<SendDirectBatchHandler> logger) : IQueryHandler<SendDirectBatch, DirectBatchResultDto>
{
    public const int MaxRecipients = 500;
    public const string RecipientNotFound = "RECIPIENT_NOT_FOUND";

    public async Task<DirectBatchResultDto> HandleAsync(SendDirectBatch command, CancellationToken cancellationToken)
    {
        var ids = command.RecipientIds.Distinct().ToList();
        var recipients = await userDirectory.FindManyAsync(ids, cancellationToken);
        var found = recipients.ToDictionary(r => r.Id);
        var failed = ids.Where(id => !found.ContainsKey(id)).Select(id => new DirectBatchFailureDto(id, RecipientNotFound)).ToList();

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var authorEmail = await userDirectory.TryGetAuthorEmailAsync(command.SenderId, logger, cancellationToken);
        var batch = new NotificationBatch(Guid.CreateVersion7(), command.Title, now, command.SenderId, authorEmail,
            ids.Count, found.Count, failed.Count);

        var sent = new List<(DirectoryUser Recipient, NotificationItem Notification)>();
        foreach (var recipient in recipients)
        {
            var notification = NotificationItem.CreateDirect(recipient.Id, command.Title, command.Text, command.Link,
                command.SenderId, now, batchId: batch.Id, authorEmail: authorEmail);
            repository.Add(notification);
            await publisher.PublishAsync(new NotificationPublished(notification.ToView(), recipient.Id), cancellationToken);
            sent.Add((recipient, notification));
        }

        repository.AddBatch(batch);
        await repository.SaveChangesAsync(cancellationToken);

        if (command.SendEmail)
        {
            var emailed = 0;
            foreach (var (recipient, notification) in sent)
            {
                if (await emailService.TrySendAsync(recipient, notification.ToView(), cancellationToken))
                {
                    emailed++;
                }
            }

            if (emailed > 0)
            {
                await repository.SetBatchEmailedAsync(batch.Id, emailed, cancellationToken);
            }
        }

        logger.LogInformation("Admin send {BatchId}: {Sent} sent, {Failed} unknown recipients", batch.Id, sent.Count, failed.Count);
        return new DirectBatchResultDto(batch.Id, sent.Select(s => s.Recipient.Id).ToList(), failed);
    }
}

/// <summary>"Wycofaj": hides a public announcement or update from everybody at once. Idempotent; 404 for personal notifications.</summary>
public sealed record WithdrawAnnouncement(Guid NotificationId) : ICommand;

public sealed class WithdrawAnnouncementHandler(
    INotificationRepository repository,
    IIntegrationEventPublisher publisher,
    TimeProvider timeProvider,
    ILogger<WithdrawAnnouncementHandler> logger) : ICommandHandler<WithdrawAnnouncement>
{
    public async Task HandleAsync(WithdrawAnnouncement command, CancellationToken cancellationToken)
    {
        var notification = await repository.GetAnnouncementAsync(command.NotificationId, cancellationToken)
                           ?? throw new NotificationNotFoundException(command.NotificationId);
        if (notification.IsWithdrawn)
        {
            return;
        }

        notification.Withdraw(timeProvider.GetUtcNow().UtcDateTime);
        await publisher.PublishAsync(new NotificationWithdrawn(notification.Id), cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Announcement {NotificationId} withdrawn", notification.Id);
    }
}

/// <summary>Clean-up after Identity removed an account for good (<c>UserDeleted</c>). Idempotent.</summary>
public sealed record DeleteUserData(Guid UserId) : ICommand;

public sealed class DeleteUserDataHandler(INotificationRepository repository) : ICommandHandler<DeleteUserData>
{
    public Task HandleAsync(DeleteUserData command, CancellationToken cancellationToken) =>
        repository.DeleteUserDataAsync(command.UserId, cancellationToken);
}
