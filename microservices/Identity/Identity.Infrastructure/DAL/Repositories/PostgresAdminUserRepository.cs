using Identity.Application.Mapping;
using Identity.Core.Admin;
using Identity.Core.Dictionary;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Preferences;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;
using Shared.Core.Access;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresAdminUserRepository(IdentityDbContext dbContext) : IAdminUserRepository
{
    public async Task<AdminUserPage> GetPageAsync(AdminUserQuery query, AdminUserCursor? after, int limit, DateTime now,
        TimeSpan retention, CancellationToken cancellationToken)
    {
        var matching = Search(query);
        var counts = await CountAsync(matching, now, cancellationToken);
        var filtered = ByStatus(matching, query.Status, now);
        var total = await filtered.CountAsync(cancellationToken);

        if (after is not null)
        {
            // Keyset: rows after the last one of the previous page in the order (CreatedAt desc, Id desc).
            filtered = filtered.Where(u => u.CreatedAt < after.CreatedAt
                                           || (u.CreatedAt == after.CreatedAt && u.Id.CompareTo(after.Id) < 0));
        }

        var rows = await Project(filtered.OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id).Take(limit + 1), now)
            .ToListAsync(cancellationToken);
        var items = rows.Take(limit).Select(r => ToListItem(r, retention)).ToList();
        return new AdminUserPage(items, rows.Count > limit, total, counts);
    }

    public async Task<IReadOnlyList<AdminUserListItemDto>> GetAllAsync(AdminUserQuery query, int max, DateTime now,
        TimeSpan retention, CancellationToken cancellationToken)
    {
        var rows = await Project(ByStatus(Search(query), query.Status, now)
                .OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id).Take(max), now)
            .ToListAsync(cancellationToken);
        return rows.Select(r => ToListItem(r, retention)).ToList();
    }

    public async Task<AdminUserDto?> GetDetailsAsync(Guid id, DateTime now, TimeSpan retention, CancellationToken cancellationToken)
    {
        var all = dbContext.Identities.IgnoreQueryFilters();
        var row = await all
            .AsNoTracking()
            .Where(u => u.Id == id)
            .Select(u => new
            {
                Item = new ListRow(u.Id, u.Email, u.Role.Name,
                    u.BlockedAt != null && (u.BlockedUntil == null || u.BlockedUntil > now),
                    u.EmailConfirmedAt != null,
                    u.DeniedModules.Select(m => m.Module).ToList(),
                    u.CreatedAt, u.LastSeenAt, u.DeletedAt, u.DeactivatedAt != null, u.DeletedById == u.Id,
                    u.TwoFactorEnabledAt != null),
                u.EmailConfirmedAt,
                u.LastSignInAt,
                u.TermsAcceptedAt,
                u.TermsVersion,
                Language = u.Preferences == null ? (UserLanguage?)null : u.Preferences.Language,
                EmailNotifications = u.Preferences == null ? (bool?)null : u.Preferences.EmailNotifications,
                u.BlockedAt,
                u.BlockedUntil,
                u.BlockReason,
                u.ShowBlockReason,
                u.BlockedById,
                u.DeactivatedAt,
                BlockedByEmail = all.Where(a => a.Id == u.BlockedById).Select(a => a.Email).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        var item = ToListItem(row.Item, retention);
        // An expired block is history: the panel shows the account as active.
        var block = row.BlockedAt is { } blockedAt && row.Item.Blocked
            ? new AdminBlockDto(blockedAt, row.BlockedUntil, row.BlockReason, row.ShowBlockReason,
                row.BlockedById is { } byId ? new ActorDto(byId, row.BlockedByEmail ?? string.Empty) : null)
            : null;

        return new AdminUserDto(item.Id, item.Email, item.Role, item.Status,
            item.DeniedModules, item.CreatedAt, item.LastSeenAt, item.DeletedAt, item.PurgeAt,
            row.EmailConfirmedAt, row.LastSignInAt, row.TermsAcceptedAt, row.TermsVersion,
            new AdminPreferencesDto(PreferenceValues.ToValue(row.Language ?? UserPreferences.DefaultLanguage),
                row.EmailNotifications ?? UserPreferences.DefaultEmailNotifications),
            block, row.DeactivatedAt, item.DeletedBySelf, item.TwoFactorEnabled);
    }

    public async Task<_Identity?> GetForUpdateLockedAsync(Guid id, CancellationToken cancellationToken) =>
        await AccountStampLock.LockByIdAsync(dbContext, id, cancellationToken) ? await GetForUpdateAsync(id, cancellationToken) : null;

    public Task<_Identity?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Identities
            .IgnoreQueryFilters()
            .Include(u => u.Role)
            .Include(u => u.Preferences)
            .Include(u => u.DeniedModules)
            .Include(u => u.RecoveryCodes)
            .AsSplitQuery()
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken);

    public async Task<Role> GetRoleAsync(string name, CancellationToken cancellationToken) =>
        await dbContext.Roles.SingleOrDefaultAsync(r => r.Name == name, cancellationToken)
        ?? throw new InvalidOperationException($"Role '{name}' is missing; the database was not seeded.");

    public Task<int> CountActiveAdministratorsAsync(Guid exceptUserId, DateTime now, CancellationToken cancellationToken) =>
        // The query filter already leaves deleted accounts out.
        dbContext.Identities.CountAsync(u => u.Id != exceptUserId
                                             && u.Role.Name == UserRoleDictionary.Administrator
                                             && u.DeactivatedAt == null
                                             && !(u.BlockedAt != null && (u.BlockedUntil == null || u.BlockedUntil > now)),
            cancellationToken);

    public Task<string?> GetEmailAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Identities.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == id)
            .Select(u => (string?)u.Email)
            .SingleOrDefaultAsync(cancellationToken);

    public void AddAudit(AdminAuditEntry entry) => dbContext.AdminAuditEntries.Add(entry);

    public async Task<IReadOnlyList<AdminAuditEntry>> GetAuditAsync(Guid userId, DateTime? beforeAt, Guid? beforeId, int take,
        CancellationToken cancellationToken)
    {
        var query = dbContext.AdminAuditEntries.AsNoTracking().Where(e => e.TargetUserId == userId);
        if (beforeAt is { } at && beforeId is { } id)
        {
            query = query.Where(e => e.At < at || (e.At == at && e.Id.CompareTo(id) < 0));
        }

        return await query.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(take).ToListAsync(cancellationToken);
    }

    public Task<DateTime?> GetLastAuditAtAsync(Guid userId, string action, CancellationToken cancellationToken) =>
        dbContext.AdminAuditEntries.AsNoTracking()
            .Where(e => e.TargetUserId == userId && e.Action == action)
            .OrderByDescending(e => e.At)
            .Select(e => (DateTime?)e.At)
            .FirstOrDefaultAsync(cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);

    public async Task<IReadOnlyList<UserAccessChanged>> GetAccessChangesSinceAsync(DateTime since, CancellationToken cancellationToken) =>
        await dbContext.Identities.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.AccessChangedAt != null && u.AccessChangedAt >= since)
            .Select(u => new UserAccessChanged(u.Id, u.AccessStamp, u.AccessChangedAt ?? since))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetDeletedBeforeAsync(DateTime cutoff, int take, CancellationToken cancellationToken) =>
        await dbContext.Identities.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.DeletedAt != null && u.DeletedAt < cutoff)
            .OrderBy(u => u.DeletedAt)
            .Select(u => u.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetExpiredBlocksAsync(DateTime now, int take, CancellationToken cancellationToken) =>
        await dbContext.Identities.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.DeletedAt == null && u.BlockedAt != null && u.BlockedUntil != null && u.BlockedUntil <= now)
            .OrderBy(u => u.BlockedUntil)
            .Select(u => u.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task<int> PurgeAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        // Preferences, denied modules and audit entries are removed by their cascading foreign keys.
        dbContext.Identities.IgnoreQueryFilters()
            .Where(u => ids.Contains(u.Id) && u.DeletedAt != null)
            .ExecuteDeleteAsync(cancellationToken);

    /// <summary>Text and role filters; deleted accounts are included (the status decides about them).</summary>
    private IQueryable<_Identity> Search(AdminUserQuery query)
    {
        var users = dbContext.Identities.IgnoreQueryFilters().AsNoTracking();
        if (query.Text is { } text)
        {
            var pattern = $"%{EscapeLike(text)}%";
            users = users.Where(u => EF.Functions.ILike(u.Email, pattern, "\\"));
        }

        if (query.Role is { } role)
        {
            users = users.Where(u => u.Role.Name == role);
        }

        return users;
    }

    private static IQueryable<_Identity> ByStatus(IQueryable<_Identity> users, AdminUserStatus? status, DateTime now) => status switch
    {
        null => users.Where(u => u.DeletedAt == null),
        AdminUserStatus.Deleted => users.Where(u => u.DeletedAt != null),
        AdminUserStatus.Blocked => users.Where(u => u.DeletedAt == null && u.BlockedAt != null && (u.BlockedUntil == null || u.BlockedUntil > now)),
        AdminUserStatus.Deactivated => users.Where(u => u.DeletedAt == null && u.DeactivatedAt != null
                                                        && !(u.BlockedAt != null && (u.BlockedUntil == null || u.BlockedUntil > now))),
        AdminUserStatus.Pending => users.Where(u => u.DeletedAt == null && u.DeactivatedAt == null && u.EmailConfirmedAt == null
                                                    && !(u.BlockedAt != null && (u.BlockedUntil == null || u.BlockedUntil > now))),
        AdminUserStatus.Active => users.Where(u => u.DeletedAt == null && u.DeactivatedAt == null && u.EmailConfirmedAt != null
                                                   && !(u.BlockedAt != null && (u.BlockedUntil == null || u.BlockedUntil > now))),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static async Task<AdminUserCountsDto> CountAsync(IQueryable<_Identity> users, DateTime now, CancellationToken cancellationToken)
    {
        // One aggregate query for all tabs.
        var counts = await users
            .GroupBy(_ => 1)
            .Select(g => new
            {
                All = g.Count(u => u.DeletedAt == null),
                Blocked = g.Count(u => u.DeletedAt == null && u.BlockedAt != null && (u.BlockedUntil == null || u.BlockedUntil > now)),
                Pending = g.Count(u => u.DeletedAt == null && u.DeactivatedAt == null && u.EmailConfirmedAt == null
                                       && !(u.BlockedAt != null && (u.BlockedUntil == null || u.BlockedUntil > now))),
                Deactivated = g.Count(u => u.DeletedAt == null && u.DeactivatedAt != null
                                           && !(u.BlockedAt != null && (u.BlockedUntil == null || u.BlockedUntil > now))),
                Deleted = g.Count(u => u.DeletedAt != null),
            })
            .SingleOrDefaultAsync(cancellationToken);

        return counts is null
            ? new AdminUserCountsDto(0, 0, 0, 0, 0)
            : new AdminUserCountsDto(counts.All, counts.All - counts.Blocked - counts.Pending - counts.Deactivated, counts.Pending,
                counts.Blocked, counts.Deleted, counts.Deactivated);
    }

    private static IQueryable<ListRow> Project(IQueryable<_Identity> users, DateTime now) =>
        users.Select(u => new ListRow(u.Id, u.Email, u.Role.Name,
            u.BlockedAt != null && (u.BlockedUntil == null || u.BlockedUntil > now),
            u.EmailConfirmedAt != null,
            u.DeniedModules.Select(m => m.Module).ToList(),
            u.CreatedAt, u.LastSeenAt, u.DeletedAt, u.DeactivatedAt != null, u.DeletedById == u.Id,
            u.TwoFactorEnabledAt != null));

    private static AdminUserListItemDto ToListItem(ListRow row, TimeSpan retention)
    {
        var status = row.DeletedAt is not null ? AdminUserStatus.Deleted
            : row.Blocked ? AdminUserStatus.Blocked
            : row.Deactivated ? AdminUserStatus.Deactivated
            : row.EmailConfirmed ? AdminUserStatus.Active
            : AdminUserStatus.Pending;
        return new AdminUserListItemDto(row.Id, row.Email,
            row.Role, AdminUserStatusValues.ToValue(status), row.DeniedModules.Order(StringComparer.Ordinal).ToList(),
            row.CreatedAt, row.LastSeenAt, row.DeletedAt, row.DeletedAt + retention,
            row.DeletedAt is not null && row.DeletedBySelf, row.TwoFactorEnabled);
    }

    /// <summary>% and _ typed by the administrator are searched for literally.</summary>
    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private sealed record ListRow(
        Guid Id,
        string Email,
        string Role,
        bool Blocked,
        bool EmailConfirmed,
        List<string> DeniedModules,
        DateTime CreatedAt,
        DateTime? LastSeenAt,
        DateTime? DeletedAt,
        bool Deactivated,
        bool DeletedBySelf,
        bool TwoFactorEnabled);
}
