using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresKnownBrowserRepository(IdentityDbContext dbContext) : IKnownBrowserRepository
{
    public Task<Guid?> FindUserIdAsync(string email, string browserHash, DateTime validSince, CancellationToken cancellationToken) =>
        dbContext.Identities.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.Email == email && dbContext.KnownBrowsers.Any(b =>
                b.UserId == u.Id && b.BrowserHash == browserHash && b.LastSeenAt > validSince))
            .Select(u => (Guid?)u.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> RememberAsync(Guid userId, string browserHash, DateTime now, CancellationToken cancellationToken)
    {
        const int maxRegisterAttempts = 3;
        for (var attempt = 0; attempt < maxRegisterAttempts; attempt++)
        {
            // The unique key gives the sign-in alert to the one transaction that inserts the browser.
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

            // Cleanup removed the old row between INSERT and UPDATE: register it again.
        }

        throw new InvalidOperationException("The browser could not be registered.");
    }

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.KnownBrowsers.Where(b => b.LastSeenAt < before).ExecuteDeleteAsync(cancellationToken);
}
