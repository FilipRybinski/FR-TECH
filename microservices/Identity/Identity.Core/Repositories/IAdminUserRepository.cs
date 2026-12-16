using Identity.Core.Admin;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Shared.Core.Access;

namespace Identity.Core.Repositories;

/// <param name="Text">Contained in the e-mail, case-insensitive.</param>
/// <param name="Status">null = every account that is not deleted.</param>
/// <param name="Role">Stored role name, or null for all roles.</param>
public sealed record AdminUserQuery(string? Text, AdminUserStatus? Status, string? Role);

/// <summary>Keyset position: the last row of the previous page (newest accounts first).</summary>
public sealed record AdminUserCursor(DateTime CreatedAt, Guid Id);

public sealed record AdminUserPage(IReadOnlyList<AdminUserListItemDto> Items, bool HasMore, int Total, AdminUserCountsDto Counts);

/// <summary>Accounts as the admin panel reads and changes them; deleted accounts are included.</summary>
public interface IAdminUserRepository
{
    Task<AdminUserPage> GetPageAsync(AdminUserQuery query, AdminUserCursor? after, int limit, DateTime now,
        TimeSpan retention, CancellationToken cancellationToken);

    /// <summary>Every matching account, newest first, at most <paramref name="max"/> (CSV export).</summary>
    Task<IReadOnlyList<AdminUserListItemDto>> GetAllAsync(AdminUserQuery query, int max, DateTime now, TimeSpan retention,
        CancellationToken cancellationToken);

    Task<AdminUserDto?> GetDetailsAsync(Guid id, DateTime now, TimeSpan retention, CancellationToken cancellationToken);

    /// <summary>Tracked, with role, preferences and denied modules, deleted accounts too; null when it does not exist.</summary>
    Task<_Identity?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Like <see cref="GetForUpdateAsync"/>, but locks the database row first (<c>FOR UPDATE</c>, until the end of the
    /// transaction), so the state read afterwards cannot change under the caller. Call it inside a transaction.
    /// </summary>
    Task<_Identity?> GetForUpdateLockedAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Tracked role by stored name.</summary>
    Task<Role> GetRoleAsync(string name, CancellationToken cancellationToken);

    /// <summary>Administrators who can act now (not blocked, not deleted), other than <paramref name="exceptUserId"/>.</summary>
    Task<int> CountActiveAdministratorsAsync(Guid exceptUserId, DateTime now, CancellationToken cancellationToken);

    /// <summary>The address to copy into the audit; null when the account does not exist.</summary>
    Task<string?> GetEmailAsync(Guid id, CancellationToken cancellationToken);

    void AddAudit(AdminAuditEntry entry);

    /// <summary>Newest first, entries older than the cursor (time, id).</summary>
    Task<IReadOnlyList<AdminAuditEntry>> GetAuditAsync(Guid userId, DateTime? beforeAt, Guid? beforeId, int take,
        CancellationToken cancellationToken);

    /// <summary>Time of the newest audit entry with <paramref name="action"/>, or null.</summary>
    Task<DateTime?> GetLastAuditAtAsync(Guid userId, string action, CancellationToken cancellationToken);

    /// <summary>Saves tracked changes and the messages published before it (outbox) in one transaction.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Current access stamps of users whose access changed since <paramref name="since"/> (decision D2).</summary>
    Task<IReadOnlyList<UserAccessChanged>> GetAccessChangesSinceAsync(DateTime since, CancellationToken cancellationToken);

    /// <summary>Ids of accounts deleted before <paramref name="cutoff"/>.</summary>
    Task<IReadOnlyList<Guid>> GetDeletedBeforeAsync(DateTime cutoff, int take, CancellationToken cancellationToken);

    /// <summary>Ids of accounts (not deleted) whose timed block ended at or before <paramref name="now"/> and was not lifted yet.</summary>
    Task<IReadOnlyList<Guid>> GetExpiredBlocksAsync(DateTime now, int take, CancellationToken cancellationToken);

    /// <summary>Removes the accounts for good (preferences, modules and audit go with them).</summary>
    Task<int> PurgeAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}
