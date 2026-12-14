using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Preferences;
using Identity.Application.Mapping;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresUserIdentityRepository(IdentityDbContext dbContext) : IUserIdentityRepository
{
    public async Task<IdentityDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        // One query with a LEFT JOIN on the 1–1 preferences table; the password hash is never read.
        var user = await dbContext.Identities
            .AsNoTracking()
            .Where(u => u.Id == id)
            .Select(u => new
            {
                u.Id, u.Email, u.Name, u.Surname, u.Preferences, Role = u.Role.Name,
                DeniedModules = u.DeniedModules.Select(m => m.Module).ToList(),
                GoogleLinked = u.GoogleSubject != null,
                u.HasPassword,
                TwoFactor = u.TwoFactorEnabledAt != null && u.TwoFactorSecret != null,
            })
            .SingleOrDefaultAsync(cancellationToken);

        return user is null
            ? null
            : new IdentityDto(user.Id, user.Email, user.Name, user.Surname, user.Preferences.ToDto(), user.Role,
                user.DeniedModules.Order(StringComparer.Ordinal).ToList(), user.GoogleLinked, user.HasPassword, user.TwoFactor);
    }

    public Task<_Identity?> GetByEmailAsync(string email, CancellationToken cancellationToken) =>
        dbContext.Identities
            .AsNoTracking()
            .Include(u => u.Role)
            .Include(u => u.Preferences)
            .Include(u => u.DeniedModules)
            .AsSplitQuery()
            .SingleOrDefaultAsync(u => u.Email == email, cancellationToken);

    public Task<_Identity?> GetSessionUserAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Identities
            .AsNoTracking()
            .Include(u => u.Role)
            .Include(u => u.Preferences)
            .Include(u => u.DeniedModules)
            .AsSplitQuery()
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task SetLastSignInAsync(Guid id, DateTime now, CancellationToken cancellationToken) =>
        dbContext.Identities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastSignInAt, now).SetProperty(u => u.LastSeenAt, now), cancellationToken);

    public Task TouchLastSeenAsync(Guid id, DateTime now, TimeSpan resolution, CancellationToken cancellationToken)
    {
        // Conditional, so the frequent IsAuthorized calls write at most once per resolution.
        var threshold = now - resolution;
        return dbContext.Identities
            .Where(u => u.Id == id && (u.LastSeenAt == null || u.LastSeenAt < threshold))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastSeenAt, now), cancellationToken);
    }

    public async Task<IReadOnlyList<InternalUserDto>> GetInternalUsersAsync(IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        var users = await dbContext.Identities
            .AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.Email, u.Name, u.Surname, u.Preferences, Deactivated = u.DeactivatedAt != null, EmailConfirmed = u.EmailConfirmedAt != null })
            .ToListAsync(cancellationToken);

        return users
            .Select(u =>
            {
                var preferences = u.Preferences.ToDto();
                // A deactivated account gets no notification e-mails (D-U8); its notifications still wait in the app.
                return new InternalUserDto(u.Id, u.Email, u.Name, u.Surname, preferences.EmailNotifications && !u.Deactivated,
                    preferences.Language, u.EmailConfirmed);
            })
            .ToList();
    }

    public async Task AddAsync(_Identity user, CancellationToken cancellationToken)
    {
        dbContext.Identities.Add(user);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            dbContext.Entry(user).State = EntityState.Detached;
            throw new UserAlreadyExistsException();
        }
    }

    public Task UpdatePasswordAsync(Guid id, string securedPassword, CancellationToken cancellationToken) =>
        dbContext.Identities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.Password, securedPassword)
                .SetProperty(u => u.HasPassword, true), cancellationToken);

    public async Task<bool> ConfirmEmailAsync(Guid id, DateTime confirmedAt, CancellationToken cancellationToken) =>
        await dbContext.Identities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmedAt, u => u.EmailConfirmedAt ?? confirmedAt), cancellationToken) > 0;

    public async Task<bool> ResetPasswordAsync(Guid id, string securedPassword, DateTime now, CancellationToken cancellationToken) =>
        await dbContext.Identities
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.Password, securedPassword)
                .SetProperty(u => u.EmailConfirmedAt, u => u.EmailConfirmedAt ?? now), cancellationToken) > 0;

    public bool IsEmailAlreadyExists(string email) => dbContext.Identities.Any(u => u.Email == email);

    public async Task<AccountEmailRecipient?> GetEmailRecipientAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await dbContext.Identities
            .AsNoTracking()
            .Where(u => u.Id == id)
            .Select(u => new
            {
                u.Id,
                u.Email,
                u.Name,
                u.EmailConfirmedAt,
                u.PendingEmail,
                Language = u.Preferences == null ? (UserLanguage?)null : u.Preferences.Language,
            })
            .SingleOrDefaultAsync(cancellationToken);

        return user is null
            ? null
            : new AccountEmailRecipient(
                user.Id,
                user.Email,
                user.Name,
                PreferenceValues.ToValue(user.Language ?? UserPreferences.DefaultLanguage),
                user.EmailConfirmedAt is not null,
                user.PendingEmail);
    }
}
