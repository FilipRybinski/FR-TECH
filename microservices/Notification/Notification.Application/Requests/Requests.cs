namespace Notification.Application.Requests;

// Request bodies of the HTTP API. The signed-in user's id comes from the session cookie, never from the body.

/// <param name="Type">"update" or "admin".</param>
/// <param name="ExpiresAt">Optional UTC time after which the announcement disappears.</param>
public sealed record CreateAnnouncementRequest(string Type, string Title, string Text, string? Link, DateTime? ExpiresAt);

/// <param name="SendEmail">Also e-mail the user if they allow notification e-mails (throttled).</param>
public sealed record SendDirectNotificationRequest(Guid RecipientId, string Title, string Text, string? Link, bool SendEmail = true);

/// <param name="Ids">Ids returned by the delete call ("Cofnij").</param>
public sealed record RestoreNotificationsRequest(IReadOnlyList<Guid> Ids);

/// <param name="RecipientIds">1–500 different users.</param>
/// <param name="SendEmail">Also e-mail each recipient who allows notification e-mails (throttled per recipient).</param>
public sealed record SendDirectBatchRequest(IReadOnlyList<Guid> RecipientIds, string Title, string Text, string? Link, bool SendEmail = true);
