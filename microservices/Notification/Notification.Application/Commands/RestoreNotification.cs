using Notification.Application.Events;
using Notification.Application.Services;
using Notification.Core.Exceptions;
using Notification.Core.Repositories;
using Shared.Core.Abstractions;

namespace Notification.Application.Commands;

/// <summary>
/// "Cofnij" after deleting one notification. 404 for a foreign, missing, withdrawn or expired id (the same answer for
/// all of them, nothing changes); 204 and no change when the user did not delete it (idempotent).
/// </summary>
public sealed record RestoreNotification(Guid UserId, Guid NotificationId) : ICommand;

public sealed class RestoreNotificationHandler(
    INotificationRepository repository,
    StateChangeNotifier stateChangeNotifier,
    TimeProvider timeProvider) : ICommandHandler<RestoreNotification>
{
    public async Task HandleAsync(RestoreNotification command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (!await repository.IsInScopeAsync(command.UserId, command.NotificationId, now, cancellationToken))
        {
            throw new NotificationNotFoundException(command.NotificationId);
        }

        var restored = await repository.RestoreAsync(command.UserId, [command.NotificationId], now, cancellationToken);
        await stateChangeNotifier.NotifyAsync(command.UserId, NotificationStateActions.Restored, restored, cancellationToken);
    }
}
