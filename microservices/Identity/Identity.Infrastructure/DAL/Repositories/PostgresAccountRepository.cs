using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresAccountRepository(IdentityDbContext dbContext) : IAccountRepository
{
    public Task<AccountDto?> GetAccountAsync(Guid id, CancellationToken cancellationToken) => AccountOf(u => u.Id == id, cancellationToken);

    public Task<AccountDto?> GetAccountByStampAsync(Guid id, Guid accessStamp, CancellationToken cancellationToken) =>
        AccountOf(u => u.Id == id && u.AccessStamp == accessStamp, cancellationToken);

    private Task<AccountDto?> AccountOf(System.Linq.Expressions.Expression<Func<_Identity, bool>> filter, CancellationToken cancellationToken) =>
        dbContext.Identities
            .AsNoTracking()
            .Where(filter)
            .Select(u => new AccountDto(u.Id, u.Email, u.CreatedAt, u.EmailConfirmedAt, u.HasPassword,
                u.PendingEmail, u.TwoFactorEnabledAt != null && u.TwoFactorSecret != null,
                u.TwoFactorEnabledAt == null ? 0 : u.RecoveryCodes.Count(c => c.UsedAt == null),
                new AccountGoogleDto(u.GoogleSubject != null, u.GoogleEmail),
                dbContext.TwoFactorDisableRequests
                    .Where(r => r.UserId == u.Id && r.State == TwoFactorDisableState.Pending)
                    .Select(r => new TwoFactorDisablePendingDto(r.Id, r.Mode == TwoFactorDisableMode.Trusted ? TwoFactorDisablePendingDto.Trusted : TwoFactorDisablePendingDto.Untrusted, r.CreatedAt, r.DeadlineAt))
                    .FirstOrDefault()))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<_Identity?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken, bool includeDeletedBySelf = false) =>
        Users(includeDeletedBySelf)
            .Include(u => u.Role)
            .Include(u => u.Preferences)
            .Include(u => u.DeniedModules)
            .Include(u => u.RecoveryCodes)
            .AsSplitQuery()
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken);

    public async Task<_Identity?> GetForUpdateByStampAsync(Guid id, Guid accessStamp, CancellationToken cancellationToken) =>
        await AccountStampLock.LockForUpdateAsync(dbContext, id, accessStamp, cancellationToken)
            ? await GetForUpdateAsync(id, cancellationToken)
            : null;

    public Task<_Identity?> GetUntrackedAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Identities.AsNoTracking().Include(u => u.Role).Include(u => u.Preferences)
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken);

    public async Task<_Identity?> GetForUpdateLockedAsync(Guid id, CancellationToken cancellationToken) =>
        await AccountStampLock.LockByIdAsync(dbContext, id, cancellationToken)
            ? await GetForUpdateAsync(id, cancellationToken)
            : null;

    public async Task<_Identity?> GetForClaimAsync(string email, CancellationToken cancellationToken)
    {
        if (await AccountStampLock.LockByEmailAsync(dbContext, email, cancellationToken) is not { } id)
        {
            return null;
        }

        return await dbContext.Identities
            .IgnoreQueryFilters()
            .Include(u => u.Role)
            .Include(u => u.Preferences)
            .Include(u => u.DeniedModules)
            .Include(u => u.RecoveryCodes)
            .AsSplitQuery()
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken);
    }

    public Task<_Identity?> GetForSignInAsync(string email, CancellationToken cancellationToken) =>
        Users(includeDeletedBySelf: true)
            .AsNoTracking()
            .Include(u => u.Role)
            .Include(u => u.Preferences)
            .SingleOrDefaultAsync(u => u.Email == email, cancellationToken);

    public Task<bool> IsEmailTakenAsync(string email, Guid exceptUserId, CancellationToken cancellationToken) =>
        // Deleted accounts keep their address until they are removed for good (unique index), so they count.
        dbContext.Identities.IgnoreQueryFilters().AnyAsync(u => u.Email == email && u.Id != exceptUserId, cancellationToken);

    private IQueryable<_Identity> Users(bool includeDeletedBySelf) =>
        includeDeletedBySelf
            ? dbContext.Identities.IgnoreQueryFilters().Where(u => u.DeletedAt == null || u.DeletedById == u.Id)
            : dbContext.Identities;
}
