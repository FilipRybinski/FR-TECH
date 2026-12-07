using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresRefreshTokenRepository(IdentityDbContext dbContext) : IRefreshTokenRepository
{
    public Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        dbContext.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

    public async Task AddAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        dbContext.RefreshTokens.Add(token);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> TryReplaceAsync(Guid tokenId, RefreshToken replacement, DateTime now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The condition makes the exchange happen once: of two parallel renewals only one updates the row.
        var replaced = await dbContext.RefreshTokens
            .Where(t => t.Id == tokenId && t.ReplacedAt == null && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.ReplacedAt, now)
                .SetProperty(t => t.ReplacedById, replacement.Id), cancellationToken);
        if (replaced == 0)
        {
            return false;
        }

        dbContext.RefreshTokens.Add(replacement);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public Task RevokeFamilyAsync(Guid familyId, DateTime now, CancellationToken cancellationToken) =>
        dbContext.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);

    public Task RevokeAllForUserAsync(Guid userId, DateTime now, CancellationToken cancellationToken) =>
        dbContext.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.RefreshTokens
            .Where(t => t.ExpiresAt < before || t.FamilyExpiresAt < before || t.RevokedAt < before || t.ReplacedAt < before)
            .ExecuteDeleteAsync(cancellationToken);
}
