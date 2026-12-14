using Notification.Application.Events;
using Notification.Application.Services;
using Notification.Core.DTO;
using Notification.Core.Enums;
using Notification.Core.Repositories;
using Shared.Core.Abstractions;

namespace Notification.Application.Commands;

/// <summary>
/// "Usuń wszystkie" (within the selected tab); returns the ids for "Cofnij". At most <see cref="Limits.MaxBulkIds"/> of the
/// newest notifications per call (the same number "Cofnij" accepts); more can be hidden by calling again.
/// </summary>
public sealed record DeleteAllNotifications(Guid UserId, NotificationFilter Filter) : IQuery<DeletedIdsDto>;

public sealed class DeleteAllNotificationsHandler(
    INotificationRepository repository,
    StateChangeNotifier stateChangeNotifier,
    TimeProvider timeProvider) : IQueryHandler<DeleteAllNotifications, DeletedIdsDto>
{
    public async Task<DeletedIdsDto> HandleAsync(DeleteAllNotifications command, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var ids = await repository.GetVisibleIdsAsync(command.UserId, command.Filter, unreadOnly: false, now,
            cancellationToken, take: Limits.MaxBulkIds);
        // Only what this call really hid goes back and into the event (a parallel call may have hidden some of them).
        var changed = await repository.MarkDeletedAsync(command.UserId, ids, now, cancellationToken);
        await stateChangeNotifier.NotifyAsync(command.UserId, NotificationStateActions.Deleted, changed, cancellationToken);
        return new DeletedIdsDto(changed);
    }
}
