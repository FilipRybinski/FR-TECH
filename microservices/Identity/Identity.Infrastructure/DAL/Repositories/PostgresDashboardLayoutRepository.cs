using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresDashboardLayoutRepository(IdentityDbContext dbContext) : IDashboardLayoutRepository
{
    public Task<DashboardLayout?> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.DashboardLayouts.SingleOrDefaultAsync(l => l.UserId == userId, cancellationToken);

    public async Task<bool> SaveAsync(DashboardLayout layout, CancellationToken cancellationToken)
    {
        var entry = dbContext.Entry(layout);
        if (entry.State == EntityState.Detached)
        {
            dbContext.DashboardLayouts.Add(layout);
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another device saved the first layout at the same moment.
            return false;
        }
    }
}
