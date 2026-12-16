using Identity.Core.Entities;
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

    public async Task TrustAsync(Guid userId, string browserHash, string? label, DateTime now, CancellationToken cancellationToken)
    {
        var idleSince = now - KnownBrowser.TrustIdleLifetime;
        var grantedSince = now - KnownBrowser.TrustAbsoluteLifetime;
        // The row exists (RememberAsync ran in the same transaction) unless the alert limit dropped it: then it is created here.
        // A still valid grant is kept, so re-verifying does not stretch the absolute 90 days.
        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO "KnownBrowsers" ("UserId", "BrowserHash", "FirstSeenAt", "LastSeenAt", "TrustedAt", "TrustLastUsedAt", "TrustLabel")
            VALUES ({userId}, {browserHash}, {now}, {now}, {now}, {now}, {label})
            ON CONFLICT ("UserId", "BrowserHash") DO UPDATE SET
                "TrustedAt" = CASE WHEN "KnownBrowsers"."TrustedAt" > {grantedSince} AND "KnownBrowsers"."TrustLastUsedAt" > {idleSince}
                                   THEN "KnownBrowsers"."TrustedAt" ELSE {now} END,
                "TrustLastUsedAt" = {now},
                "TrustLabel" = {label}
            """, cancellationToken);
    }

    public Task<bool> IsTrustedAsync(Guid userId, string browserHash, DateTime now, CancellationToken cancellationToken)
    {
        var idleSince = now - KnownBrowser.TrustIdleLifetime;
        var grantedSince = now - KnownBrowser.TrustAbsoluteLifetime;
        return dbContext.KnownBrowsers.AsNoTracking().AnyAsync(b => b.UserId == userId && b.BrowserHash == browserHash
            && b.TrustedAt > grantedSince && b.TrustLastUsedAt > idleSince, cancellationToken);
    }

    public async Task<IReadOnlyList<KnownBrowser>> GetTrustedAsync(Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        var idleSince = now - KnownBrowser.TrustIdleLifetime;
        var grantedSince = now - KnownBrowser.TrustAbsoluteLifetime;
        return await dbContext.KnownBrowsers.AsNoTracking()
            .Where(b => b.UserId == userId && b.TrustedAt > grantedSince && b.TrustLastUsedAt > idleSince)
            .OrderByDescending(b => b.TrustedAt)
            .ToListAsync(cancellationToken);
    }

    public Task<int> ClearTrustAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.KnownBrowsers.Where(b => b.UserId == userId && (b.TrustedAt != null || b.TrustLastUsedAt != null))
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.TrustedAt, (DateTime?)null)
                .SetProperty(b => b.TrustLastUsedAt, (DateTime?)null).SetProperty(b => b.TrustLabel, (string?)null), cancellationToken);

    public async Task<bool> RemoveTrustAsync(Guid userId, string browserHash, CancellationToken cancellationToken) =>
        await dbContext.KnownBrowsers.Where(b => b.UserId == userId && b.BrowserHash == browserHash && b.TrustedAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.TrustedAt, (DateTime?)null)
                .SetProperty(b => b.TrustLastUsedAt, (DateTime?)null).SetProperty(b => b.TrustLabel, (string?)null), cancellationToken) == 1;

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.KnownBrowsers.Where(b => b.LastSeenAt < before).ExecuteDeleteAsync(cancellationToken);
}
