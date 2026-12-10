using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

/// <summary>Every write is one SQL statement, so parallel sign-ins on several instances count correctly.</summary>
internal sealed class PostgresSignInAttemptRepository(IdentityDbContext dbContext) : ISignInAttemptRepository
{
    public async Task<DateTime?> GetLockedUntilAsync(string key, DateTime now, CancellationToken cancellationToken)
    {
        var lockedUntil = await dbContext.SignInAttempts
            .AsNoTracking()
            .Where(a => a.Key == key)
            .Select(a => a.LockedUntil)
            .SingleOrDefaultAsync(cancellationToken);
        return lockedUntil > now ? lockedUntil : null;
    }

    public async Task<DateTime?> RegisterFailureAsync(string key, DateTime now, TimeSpan window, int maxFailures,
        TimeSpan lockout, CancellationToken cancellationToken)
    {
        var windowStart = now - window;
        var lockedUntil = now + lockout;

        // Insert the first failure, or count one more; a count older than the window starts again. The failure that
        // reaches the limit locks the address and starts a new count (the next lockout needs a full series again).
        var result = await dbContext.Database.SqlQuery<DateTime?>($"""
            INSERT INTO "SignInAttempts" ("Key", "FailedCount", "WindowStartedAt", "LockedUntil")
            VALUES ({key}, 1, {now}, NULL)
            ON CONFLICT ("Key") DO UPDATE SET
                "FailedCount" = CASE
                    WHEN "SignInAttempts"."WindowStartedAt" <= {windowStart} THEN 1
                    WHEN "SignInAttempts"."FailedCount" + 1 >= {maxFailures} THEN 0
                    ELSE "SignInAttempts"."FailedCount" + 1 END,
                "WindowStartedAt" = CASE
                    WHEN "SignInAttempts"."WindowStartedAt" <= {windowStart}
                      OR "SignInAttempts"."FailedCount" + 1 >= {maxFailures} THEN {now}
                    ELSE "SignInAttempts"."WindowStartedAt" END,
                "LockedUntil" = CASE
                    WHEN "SignInAttempts"."WindowStartedAt" > {windowStart}
                     AND "SignInAttempts"."FailedCount" + 1 >= {maxFailures} THEN {lockedUntil}
                    ELSE "SignInAttempts"."LockedUntil" END
            RETURNING CASE WHEN "FailedCount" = 0 THEN "LockedUntil" END AS "Value"
            """).ToListAsync(cancellationToken);

        // The count is 0 only right after a lockout. A limit of 1 locks on the very first failure, which the INSERT
        // path cannot express.
        if (maxFailures <= 1 && result is [null])
        {
            await dbContext.SignInAttempts.Where(a => a.Key == key)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.LockedUntil, lockedUntil).SetProperty(a => a.FailedCount, 0),
                    cancellationToken);
            return lockedUntil;
        }

        return result.SingleOrDefault();
    }

    public Task ResetAsync(string key, CancellationToken cancellationToken) =>
        dbContext.SignInAttempts.Where(a => a.Key == key).ExecuteDeleteAsync(cancellationToken);

    public Task<int> DeleteStaleAsync(DateTime before, DateTime now, CancellationToken cancellationToken) =>
        dbContext.SignInAttempts
            .Where(a => a.WindowStartedAt < before && (a.LockedUntil == null || a.LockedUntil < now))
            .ExecuteDeleteAsync(cancellationToken);
}
