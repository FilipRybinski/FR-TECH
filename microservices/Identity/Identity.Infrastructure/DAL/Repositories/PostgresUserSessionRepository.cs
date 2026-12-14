using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresUserSessionRepository(IdentityDbContext dbContext) : IUserSessionRepository
{
    public async Task StartAsync(UserSession session, RefreshToken token, string browserHash,
        Func<CancellationToken, Task> onNewBrowser, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var now = session.CreatedAt;
        if (await RememberBrowserAsync(session.UserId, browserHash, now, cancellationToken))
        {
            await onNewBrowser(cancellationToken);
        }

        dbContext.UserSessions.Add(session);
        dbContext.RefreshTokens.Add(token);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<bool> RememberBrowserAsync(Guid userId, string browserHash, DateTime now, CancellationToken cancellationToken)
    {
        while (true)
        {
            // The unique key gives the alert to the one transaction that inserts the browser.
            var inserted = await dbContext.Database.ExecuteSqlAsync($"""
                INSERT INTO "KnownBrowsers" ("UserId", "BrowserHash", "FirstSeenAt", "LastSeenAt")
                VALUES ({userId}, {browserHash}, {now}, {now})
                ON CONFLICT ("UserId", "BrowserHash") DO NOTHING
                """, cancellationToken);
            if (inserted == 1)
            {
                return true;
            }

            var updated = await dbContext.Database.ExecuteSqlAsync($"""
                UPDATE "KnownBrowsers" SET "LastSeenAt" = GREATEST("LastSeenAt", {now})
                WHERE "UserId" = {userId} AND "BrowserHash" = {browserHash}
                """, cancellationToken);
            if (updated == 1)
            {
                return false;
            }

            // Cleanup removed the old row between INSERT and UPDATE. Register it as a new browser.
        }
    }

    public async Task<IReadOnlyList<UserSession>> GetActiveAsync(Guid userId, DateTime now, CancellationToken cancellationToken) =>
        await Active(now).AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.LastSeenAt)
            .ToListAsync(cancellationToken);

    public Task<bool> IsActiveAsync(Guid sessionId, DateTime now, CancellationToken cancellationToken) =>
        Active(now).AnyAsync(s => s.Id == sessionId, cancellationToken);

    public Task TouchAsync(Guid sessionId, DateTime now, TimeSpan resolution, CancellationToken cancellationToken)
    {
        var threshold = now - resolution;
        return dbContext.UserSessions
            .Where(s => s.Id == sessionId && s.LastSeenAt < threshold)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt, now), cancellationToken);
    }

    public async Task<bool> RevokeAsync(Guid userId, Guid sessionId, DateTime now, CancellationToken cancellationToken)
    {
        var revoked = await Active(now)
            .Where(s => s.Id == sessionId && s.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);
        await dbContext.RefreshTokens
            .Where(t => t.FamilyId == sessionId && t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
        return revoked == 1;
    }

    public async Task<int> RevokeAllAsync(Guid userId, Guid? keepSessionId, DateTime now, CancellationToken cancellationToken)
    {
        var revoked = await Active(now)
            .Where(s => s.UserId == userId && s.Id != keepSessionId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);
        await dbContext.RefreshTokens
            .Where(t => t.UserId == userId && t.FamilyId != keepSessionId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
        return revoked;
    }

    public Task<int> DeleteEndedAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.UserSessions
            .Where(s => s.EndsAt < before || s.RevokedAt < before)
            .ExecuteDeleteAsync(cancellationToken);

    /// <summary>Not revoked, not past its end, and with a refresh token that still renews it.</summary>
    private IQueryable<UserSession> Active(DateTime now) =>
        dbContext.UserSessions.Where(s => s.RevokedAt == null && s.EndsAt > now
            && dbContext.RefreshTokens.Any(t => t.FamilyId == s.Id && t.RevokedAt == null && t.ExpiresAt > now));
}
