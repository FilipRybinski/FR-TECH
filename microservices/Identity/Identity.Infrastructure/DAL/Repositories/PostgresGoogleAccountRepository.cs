using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresGoogleAccountRepository(IdentityDbContext dbContext) : IGoogleAccountRepository
{
    public Task<_Identity?> FindAsync(string subject, CancellationToken cancellationToken) =>
        dbContext.Identities.IgnoreQueryFilters().AsNoTracking()
            .Include(user => user.Role).Include(user => user.Preferences).Include(user => user.DeniedModules)
            .Where(user => user.DeletedAt == null || user.DeletedById == user.Id)
            .SingleOrDefaultAsync(user => user.GoogleSubject == subject, cancellationToken);

    public async Task<bool> LinkAsync(Guid userId, string subject, string email, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            return await dbContext.Identities
                .Where(user => user.Id == userId && (user.GoogleSubject == null || user.GoogleSubject == subject))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(user => user.GoogleSubject, subject)
                    .SetProperty(user => user.GoogleEmail, email)
                    // Linking the same account again keeps the first time.
                    .SetProperty(user => user.GoogleLinkedAt, user => user.GoogleSubject == null ? now : user.GoogleLinkedAt),
                    cancellationToken) == 1;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return false;
        }
    }
}
