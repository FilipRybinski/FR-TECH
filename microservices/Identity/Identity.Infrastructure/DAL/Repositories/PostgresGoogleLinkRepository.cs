using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresGoogleLinkRepository(IdentityDbContext dbContext) : IGoogleLinkRepository
{
    public async Task AddAsync(GoogleLinkRequest request, DateTime now, CancellationToken cancellationToken)
    {
        // One waiting request per account; an old, expired or used one is not kept.
        await dbContext.GoogleLinkRequests.Where(r => r.UserId == request.UserId || r.ExpiresAt < now.AddDays(-1))
            .ExecuteDeleteAsync(cancellationToken);
        dbContext.GoogleLinkRequests.Add(request);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<GoogleLinkRequest?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.GoogleLinkRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<bool> TryUseAsync(Guid id, DateTime now, CancellationToken cancellationToken) =>
        await dbContext.GoogleLinkRequests.Where(r => r.Id == id && r.UsedAt == null && r.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.UsedAt, now), cancellationToken) == 1;
}
