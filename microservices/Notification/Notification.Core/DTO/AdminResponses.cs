using System.ComponentModel.DataAnnotations;
namespace Notification.Core.DTO;

// Admin panel contract (ADMIN-PANEL § 3.5, HANDOFF "Zmiany kontraktu" 2026-12-06). Times are UTC.

public sealed record AuthorDto(Guid Id, string Name);

/// <summary>Counts of one send to chosen users.</summary>
public sealed record SentRecipientsDto(int Total, int Sent, int Failed, int Emailed);

/// <param name="Kind">update | announcement | direct</param>
/// <param name="Audience">everyone | users</param>
/// <param name="Recipients">Only for <c>direct</c>.</param>
/// <param name="Status">active | expired | withdrawn (announcements); sent | partial | failed (direct).</param>
public sealed record SentItemDto(
    Guid Id,
    [property: AllowedValues("update", "announcement", "direct")] string Kind,
    string Title,
    DateTime CreatedAt,
    AuthorDto? CreatedBy,
    [property: AllowedValues("everyone", "users")] string Audience,
    SentRecipientsDto? Recipients,
    DateTime? ExpiresAt,
    bool Withdrawn,
    [property: AllowedValues("active", "expired", "withdrawn", "sent", "partial", "failed")] string Status);

public sealed record SentPageDto(IReadOnlyList<SentItemDto> Items, string? NextCursor);

/// <param name="Code">RECIPIENT_NOT_FOUND</param>
public sealed record DirectBatchFailureDto(Guid RecipientId, string Code);

public sealed record DirectBatchResultDto(Guid BatchId, IReadOnlyList<Guid> Sent, IReadOnlyList<DirectBatchFailureDto> Failed);

/// <summary>Pushed to everybody when an announcement is withdrawn: the bell removes it.</summary>
public sealed record NotificationWithdrawnDto(Guid Id);
