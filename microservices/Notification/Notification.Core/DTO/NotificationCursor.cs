namespace Notification.Core.DTO;

/// <summary>
/// Position after which the next page starts: lists are ordered by (<see cref="CreatedAt"/>, <see cref="Id"/>) descending.
/// <see cref="Id"/> breaks ties between items created at the same time; null for a cursor made before it existed
/// (such a cursor continues strictly before <see cref="CreatedAt"/>).
/// </summary>
public sealed record NotificationCursor(DateTime CreatedAt, Guid? Id = null);
