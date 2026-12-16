using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

/// <summary>One conditional statement per reservation: it runs inside the caller's transaction, so a rollback returns only its own units.</summary>
internal sealed class PostgresSignUpCounterRepository(IdentityDbContext dbContext) : ISignUpCounterRepository
{
    public async Task<bool> TryReserveAsync(string key, int limit, DateTime now, CancellationToken cancellationToken) =>
        await ReserveAsync(key, limit, now, cancellationToken) > 0;

    public async Task<int> ReserveAsync(string key, int limit, DateTime now, CancellationToken cancellationToken)
    {
        if (limit <= 0)
        {
            return 0;
        }

        var day = now.Date;
        var reserved = await dbContext.Database.SqlQuery<int>($"""
            INSERT INTO "SignUpCounters" AS counters ("Key", "WindowStartedAt", "Count")
            VALUES ({key}, {day}, 1)
            ON CONFLICT ("Key") DO UPDATE SET
                "WindowStartedAt" = GREATEST(counters."WindowStartedAt", {day}),
                "Count" = CASE WHEN counters."WindowStartedAt" < {day} THEN 1 ELSE counters."Count" + 1 END
            WHERE counters."WindowStartedAt" < {day} OR counters."Count" < {limit}
            RETURNING counters."Count" AS "Value"
            """).ToListAsync(cancellationToken);
        return reserved.Count == 1 ? reserved[0] : 0;
    }

    public async Task<bool> TryReserveCooldownAsync(string key, TimeSpan cooldown, DateTime now, CancellationToken cancellationToken)
    {
        var cutoff = now - cooldown;
        var reserved = await dbContext.Database.SqlQuery<int>($"""
            INSERT INTO "SignUpCounters" AS counters ("Key", "WindowStartedAt", "Count")
            VALUES ({key}, {now}, 1)
            ON CONFLICT ("Key") DO UPDATE SET "WindowStartedAt" = {now}
            WHERE counters."WindowStartedAt" <= {cutoff}
            RETURNING 1 AS "Value"
            """).ToListAsync(cancellationToken);
        return reserved.Count == 1;
    }

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.SignUpCounters.Where(c => c.WindowStartedAt < before.Date).ExecuteDeleteAsync(cancellationToken);
}
