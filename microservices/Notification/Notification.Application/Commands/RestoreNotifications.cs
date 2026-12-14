using Notification.Application.Events;
using Notification.Application.Services;
using Notification.Core.DTO;
using Notification.Core.Repositories;
using Shared.Core.Abstractions;

namespace Notification.Application.Commands;

/// <summary>"Cofnij" after deleting.</summary>
public sealed record RestoreNotifications(Guid UserId, IReadOnlyList<Guid> Ids) : IQuery<RestoredIdsDto>;

public sealed class RestoreNotificationsHandler(
    INotificationRepository repository,
    StateChangeNotifier stateChangeNotifier,
    TimeProvider timeProvider) : IQueryHandler<RestoreNotifications, RestoredIdsDto>
{
    public async Task<RestoredIdsDto> HandleAsync(RestoreNotifications command, CancellationToken cancellationToken)
    {
        // The validator caps the list at Limits.MaxBulkIds; the handler keeps the same cap for callers that skip it.
        var ids = command.Ids.Distinct().Take(Limits.MaxBulkIds).ToList();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var restored = await repository.RestoreAsync(command.UserId, ids, now, cancellationToken);
        await stateChangeNotifier.NotifyAsync(command.UserId, NotificationStateActions.Restored, restored, cancellationToken);
        return new RestoredIdsDto(restored);
    }
}
