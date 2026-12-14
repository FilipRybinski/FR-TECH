using Notification.Application.Events;
using Notification.Application.Services;
using Notification.Core.Exceptions;
using Notification.Core.Repositories;
using Shared.Core.Abstractions;

namespace Notification.Application.Commands;

/// <summary>
/// Trash icon: hides one notification for the user only (soft delete, can be restored; other users keep it, an
/// administrator message addressed to the user is hidden the same way). 404 for a foreign or missing id, 204 and no
/// change when the user already deleted it.
/// </summary>
public sealed record DeleteNotification(Guid UserId, Guid NotificationId) : ICommand;

public sealed class DeleteNotificationHandler(
    INotificationRepository repository,
    StateChangeNotifier stateChangeNotifier,
    TimeProvider timeProvider) : ICommandHandler<DeleteNotification>
{
    public async Task HandleAsync(DeleteNotification command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (!await repository.IsInScopeAsync(command.UserId, command.NotificationId, now, cancellationToken))
        {
            throw new NotificationNotFoundException(command.NotificationId);
        }

        // Already deleted by this user: nothing to do (idempotent, no second state change to the other tabs).
        if (!await repository.IsVisibleAsync(command.UserId, command.NotificationId, now, cancellationToken))
        {
            return;
        }

        await repository.MarkDeletedAsync(command.UserId, [command.NotificationId], now, cancellationToken);
        await stateChangeNotifier.NotifyAsync(command.UserId, NotificationStateActions.Deleted, [command.NotificationId],
            cancellationToken);
    }
}
