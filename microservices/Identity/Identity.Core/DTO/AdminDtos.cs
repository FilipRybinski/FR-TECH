using Identity.Core.Dictionary;
using System.ComponentModel.DataAnnotations;
namespace Identity.Core.DTO;

// Admin panel contract (ADMIN-PANEL § 3.2, HANDOFF "Zmiany kontraktu" 2026-12-06). Times are UTC.

/// <param name="Status">active | pending | blocked | deactivated | deleted</param>
/// <param name="DeletedAt">Set only for deleted accounts; the data is removed <c>purgeAt</c> after it.</param>
/// <param name="DeletedBySelf">The user deleted the account themselves (D-U8): signing in within the retention restores it.</param>
/// <param name="TwoFactorEnabled">Two-step verification is on (the secret is never shown, D-U5).</param>
public sealed record AdminUserListItemDto(
    Guid Id,
    string Email,
    string Name,
    string Surname,
    string Initials,
    [property: AllowedValues(UserRoleDictionary.User, UserRoleDictionary.Administrator)] string Role,
    [property: AllowedValues("active", "pending", "blocked", "deactivated", "deleted")] string Status,
    IReadOnlyList<string> DeniedModules,
    DateTime CreatedAt,
    DateTime? LastSeenAt,
    DateTime? DeletedAt,
    DateTime? PurgeAt,
    bool DeletedBySelf = false,
    bool TwoFactorEnabled = false);

/// <summary>Numbers for the status tabs, counted with the search text and role filter but without the status filter.</summary>
public sealed record AdminUserCountsDto(int All, int Active, int Pending, int Blocked, int Deleted, int Deactivated = 0);

/// <param name="Total">Number of accounts matching all filters (status too).</param>
public sealed record AdminUserPageDto(
    IReadOnlyList<AdminUserListItemDto> Items,
    string? NextCursor,
    int Total,
    AdminUserCountsDto Counts);

public sealed record ActorDto(Guid Id, string Name);

public sealed record AdminBlockDto(DateTime BlockedAt, DateTime? Until, string? Reason, bool ShowReason, ActorDto? BlockedBy);

/// <summary>The user's preferences as the administrator sees them (read only).</summary>
public sealed record AdminPreferencesDto([property: AllowedValues("pl", "en")] string Language, bool EmailNotifications);

public sealed record AdminUserDto(
    Guid Id,
    string Email,
    string Name,
    string Surname,
    string Initials,
    [property: AllowedValues(UserRoleDictionary.User, UserRoleDictionary.Administrator)] string Role,
    [property: AllowedValues("active", "pending", "blocked", "deactivated", "deleted")] string Status,
    IReadOnlyList<string> DeniedModules,
    DateTime CreatedAt,
    DateTime? LastSeenAt,
    DateTime? DeletedAt,
    DateTime? PurgeAt,
    DateTime? EmailConfirmedAt,
    DateTime? LastSignInAt,
    DateTime? TermsAcceptedAt,
    string? TermsVersion,
    AdminPreferencesDto Preferences,
    AdminBlockDto? Block,
    DateTime? DeactivatedAt = null,
    bool DeletedBySelf = false,
    bool TwoFactorEnabled = false);

/// <param name="Details">Action-specific values, e.g. <c>{ from, to }</c> for <c>role-changed</c>; null when there are none.</param>
/// <param name="Actor">The administrator; null when the user or the system did it.</param>
public sealed record AuditEntryDto(Guid Id, string Action, System.Text.Json.JsonElement? Details, ActorDto? Actor, DateTime At);

public sealed record AuditPageDto(IReadOnlyList<AuditEntryDto> Items, string? NextCursor);

public sealed record BulkFailureDto(Guid Id, string Code, string Reason);

/// <summary>Result of a bulk action: always 200, failures per account.</summary>
public sealed record BulkResultDto(IReadOnlyList<Guid> Succeeded, IReadOnlyList<BulkFailureDto> Failed);

/// <summary>A user for other services (batch lookup), same fields as <see cref="InternalUserDto"/>.</summary>
public sealed record InternalUsersDto(IReadOnlyList<InternalUserDto> Users);
