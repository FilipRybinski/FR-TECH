using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresKnownBrowserRepository(IdentityDbContext dbContext) : IKnownBrowserRepository
{
    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.KnownBrowsers.Where(b => b.LastSeenAt < before).ExecuteDeleteAsync(cancellationToken);
}
