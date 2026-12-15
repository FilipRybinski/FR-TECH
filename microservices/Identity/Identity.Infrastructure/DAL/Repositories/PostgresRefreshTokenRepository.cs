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

    public async Task<RefreshReplacement> TryReplaceAsync(Guid tokenId, RefreshToken replacement, Guid accessStamp, DateTime now,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Before anything is written: the account row is locked FOR SHARE with the stamp the renewal saw. A change of the
        // account that commits first leaves no row (refused); one that is still open waits for this transaction, and its
        // revocation of the account's tokens runs after it, so it covers the token written here.
        if (!await AccountStampLock.HoldsAsync(dbContext, replacement.UserId, accessStamp, cancellationToken))
        {
            return RefreshReplacement.AccountChanged;
        }

        // The condition makes the exchange happen once: of two parallel renewals only one updates the row. A session that
        // was signed out (its row is revoked) is not renewed even when one of its tokens was left behind.
        var replaced = await dbContext.RefreshTokens
            .Where(t => t.Id == tokenId && t.UserId == replacement.UserId && t.FamilyId == replacement.FamilyId
                && t.ReplacedAt == null && t.RevokedAt == null && t.ExpiresAt > now && t.FamilyExpiresAt > now
                && !dbContext.UserSessions.Any(s => s.Id == t.FamilyId && s.RevokedAt != null))
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.ReplacedAt, now)
                .SetProperty(t => t.ReplacedById, replacement.Id), cancellationToken);
        if (replaced == 0)
        {
            return RefreshReplacement.Lost;
        }

        dbContext.RefreshTokens.Add(replacement);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return RefreshReplacement.Replaced;
    }

    public async Task<bool> CanRenewDuringGraceAsync(Guid tokenId, Guid userId, Guid accessStamp, DateTime now, TimeSpan grace,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        if (!await AccountStampLock.HoldsAsync(dbContext, userId, accessStamp, cancellationToken))
        {
            return false;
        }

        var cutoff = now - grace;
        var usable = await dbContext.RefreshTokens.AnyAsync(t => t.Id == tokenId && t.UserId == userId
            && t.RevokedAt == null && t.ReplacedAt >= cutoff && t.ExpiresAt > now && t.FamilyExpiresAt > now
            && !dbContext.UserSessions.Any(s => s.Id == t.FamilyId && s.RevokedAt != null),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return usable;
    }

    // The session row ends with its tokens, so the settings list never shows a signed-out device.
    public async Task RevokeFamilyAsync(Guid familyId, DateTime now, CancellationToken cancellationToken)
    {
        await dbContext.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
        await dbContext.UserSessions
            .Where(s => s.Id == familyId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);
    }

    public async Task RevokeAllForUserAsync(Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        await dbContext.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
        await dbContext.UserSessions
            .Where(s => s.UserId == userId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);
    }

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.RefreshTokens
            .Where(t => t.ExpiresAt < before || t.FamilyExpiresAt < before || t.RevokedAt < before || t.ReplacedAt < before)
            .ExecuteDeleteAsync(cancellationToken);
}
