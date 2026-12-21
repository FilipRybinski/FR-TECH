using Identity.Application.Mapping;
using Identity.Core.Dictionary;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Repositories;
using Shared.Core.Access;

namespace FrTech.Identity.Tests.Unit;

/// <summary>Accounts of the admin panel in memory; changes count as saved after <see cref="SaveChangesAsync"/>.</summary>
internal sealed class FakeAdminUserRepository : IAdminUserRepository
{
    public Role UserRole { get; } = NewRole(UserRoleDictionary.User);
    public Role AdministratorRole { get; } = NewRole(UserRoleDictionary.Administrator);
    public List<_Identity> Users { get; } = [];
    public List<AdminAuditEntry> Audit { get; } = [];
    public int Saves { get; private set; }

    private readonly List<AdminAuditEntry> _pendingAudit = [];

    public _Identity Add(string email, bool administrator = false, bool confirmed = true)
    {
        var role = administrator ? AdministratorRole : UserRole;
        var user = new _Identity(email, "hash", role.Id, "2026-12-05", DateTime.UtcNow);
        user.ChangeRole(role, DateTime.UtcNow.AddDays(-1));
        if (confirmed)
        {
            user.ConfirmEmail(DateTime.UtcNow.AddDays(-1));
        }

        Users.Add(user);
        return user;
    }

    public Task<AdminUserPage> GetPageAsync(AdminUserQuery query, AdminUserCursor? after, int limit, DateTime now,
        TimeSpan retention, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<AdminUserListItemDto>> GetAllAsync(AdminUserQuery query, int max, DateTime now, TimeSpan retention,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<AdminUserDto?> GetDetailsAsync(Guid id, DateTime now, TimeSpan retention, CancellationToken cancellationToken)
    {
        var u = Users.SingleOrDefault(x => x.Id == id);
        return Task.FromResult(u is null
            ? null
            : new AdminUserDto(u.Id, u.Email, u.Role.Name,
                u.IsDeleted ? "deleted" : u.IsBlockedAt(now) ? "blocked" : u.IsEmailConfirmed ? "active" : "pending",
                u.DeniedModules.Select(m => m.Module).ToList(), u.CreatedAt, u.LastSeenAt, u.DeletedAt, u.DeletedAt + retention,
                u.EmailConfirmedAt, u.LastSignInAt, u.TermsAcceptedAt, u.TermsVersion, new AdminPreferencesDto("pl", true), null));
    }

    public Task<_Identity?> GetForUpdateLockedAsync(Guid id, CancellationToken cancellationToken) => GetForUpdateAsync(id, cancellationToken);

    public Task<_Identity?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Users.SingleOrDefault(u => u.Id == id));

    public Task<Role> GetRoleAsync(string name, CancellationToken cancellationToken) =>
        Task.FromResult(name == UserRoleDictionary.Administrator ? AdministratorRole : UserRole);

    public Task<int> CountActiveAdministratorsAsync(Guid exceptUserId, DateTime now, CancellationToken cancellationToken) =>
        Task.FromResult(Users.Count(u => u.Id != exceptUserId && u.IsActiveAdministratorAt(now)));

    public Task<string?> GetEmailAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Users.SingleOrDefault(u => u.Id == id) is { } u ? u.Email : null);

    public void AddAudit(AdminAuditEntry entry) => _pendingAudit.Add(entry);

    public Task<IReadOnlyList<AdminAuditEntry>> GetAuditAsync(Guid userId, DateTime? beforeAt, Guid? beforeId, int take,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AdminAuditEntry>>(Audit.Where(e => e.TargetUserId == userId)
            .Where(e => beforeAt is null || e.At < beforeAt || (e.At == beforeAt && e.Id.CompareTo(beforeId) < 0))
            .OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Take(take).ToList());

    public Task<DateTime?> GetLastAuditAtAsync(Guid userId, string action, CancellationToken cancellationToken) =>
        Task.FromResult(Audit.Where(e => e.TargetUserId == userId && e.Action == action).Select(e => (DateTime?)e.At).Max());

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;
        Audit.AddRange(_pendingAudit);
        _pendingAudit.Clear();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<UserAccessChanged>> GetAccessChangesSinceAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<UserAccessChanged>>(Users.Where(u => u.AccessChangedAt >= since)
            .Select(u => new UserAccessChanged(u.Id, u.AccessStamp, u.AccessChangedAt!.Value)).ToList());

    public Task<IReadOnlyList<Guid>> GetDeletedBeforeAsync(DateTime cutoff, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(Users.Where(u => u.DeletedAt < cutoff).Select(u => u.Id).Take(take).ToList());

    public Task<IReadOnlyList<Guid>> GetExpiredBlocksAsync(DateTime now, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(Users.Where(u => !u.IsDeleted && u.BlockedAt != null && u.BlockedUntil <= now)
            .Select(u => u.Id).Take(take).ToList());

    public Task<int> PurgeAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Task.FromResult(Users.RemoveAll(u => ids.Contains(u.Id) && u.IsDeleted));

    private static Role NewRole(string name)
    {
        var role = new Role(name);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, Guid.NewGuid());
        return role;
    }
}
