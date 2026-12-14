using Microsoft.Extensions.Options;
using Notification.Application.Mapping;
using Notification.Core.Configuration;
using Notification.Core.DTO;
using Notification.Core.Repositories;
using Shared.Core.Abstractions;

namespace Notification.Application.Queries;

/// <summary>
/// The inbox of a user: visible notifications sent by an administrator, newest first.
/// <paramref name="UnreadOnly"/> keeps the ones the user has not read.
/// </summary>
public sealed record GetInbox(Guid UserId, bool UnreadOnly, string? Cursor, int? Limit) : IQuery<NotificationPageDto>;

public sealed class GetInboxHandler(
    INotificationRepository repository,
    IOptions<NotificationConfiguration> options,
    TimeProvider timeProvider) : IQueryHandler<GetInbox, NotificationPageDto>
{
    public async Task<NotificationPageDto> HandleAsync(GetInbox query, CancellationToken cancellationToken)
    {
        var configuration = options.Value;
        var limit = Math.Clamp(query.Limit ?? configuration.DefaultPageSize, 1, configuration.MaxPageSize);
        var before = Cursor.Decode(query.Cursor);

        // One extra row tells whether another page exists.
        var rows = await repository.GetInboxAsync(query.UserId, query.UnreadOnly, before, limit + 1,
            timeProvider.GetUtcNow().UtcDateTime, cancellationToken);

        var page = rows.Take(limit).Select(r => r.ToDto()).ToList();
        var nextCursor = rows.Count > limit ? Cursor.Encode(rows[limit - 1].CreatedAt) : null;
        return new NotificationPageDto(page, nextCursor);
    }
}
