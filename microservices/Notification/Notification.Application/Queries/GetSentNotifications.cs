using Notification.Application.Mapping;
using Notification.Core.DTO;
using Notification.Core.Exceptions;
using Notification.Core.Repositories;
using Shared.Core.Abstractions;

namespace Notification.Application.Queries;

/// <summary>"Wysłane" in the admin panel: announcements, updates and sends to chosen users, newest first.</summary>
/// <param name="Type">update | admin | direct (the tabs), or null for all.</param>
/// <param name="Query">Part of the title.</param>
public sealed record GetSentNotifications(string? Type, string? Query, string? Cursor, int? Limit) : IQuery<SentPageDto>;

public sealed class GetSentNotificationsHandler(INotificationRepository repository, TimeProvider timeProvider)
    : IQueryHandler<GetSentNotifications, SentPageDto>
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;

    public async Task<SentPageDto> HandleAsync(GetSentNotifications query, CancellationToken cancellationToken)
    {
        var kind = query.Type?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "update" => "update",
            "admin" or "announcement" => "announcement",
            "direct" => "direct",
            _ => throw new InvalidSentTypeException(query.Type),
        };

        var limit = Math.Clamp(query.Limit ?? DefaultLimit, 1, MaxLimit);
        var items = await repository.GetSentAsync(kind, string.IsNullOrWhiteSpace(query.Query) ? null : query.Query.Trim(),
            Cursor.Decode(query.Cursor)?.CreatedAt, limit + 1, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);

        var page = items.Take(limit).ToList();
        return new SentPageDto(page, items.Count > limit ? Cursor.Encode(page[^1].CreatedAt) : null);
    }
}
