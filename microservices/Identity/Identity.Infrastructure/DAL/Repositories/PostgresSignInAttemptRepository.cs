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

    public async Task<SignInReservation> ReserveAsync(string key, DateTime now, TimeSpan window, int maxFailures,
        TimeSpan lockout, CancellationToken cancellationToken)
    {
        var windowStart = now - window;
        var lockedUntil = now + lockout;

        // The upsert decides under the row lock. Return the observed deadline even when this caller got no reservation.
        // The sequence distinguishes delayed completions after cleanup or a new window. The array records grant order,
        // which can differ from sequence allocation order when concurrent transactions compete for the row.
        var result = await dbContext.Database.SqlQuery<SignInReservation>($"""
            WITH slot AS (SELECT nextval('"SignInReservationNumbers"') AS number)
            INSERT INTO "SignInAttempts" AS attempts
                ("Key", "FailedCount", "WindowStartedAt", "LockedUntil", "Reservations", "LockReservation")
            SELECT {key}, CASE WHEN {maxFailures} <= 1 THEN 0 ELSE 1 END, {now},
                CASE WHEN {maxFailures} <= 1 THEN {lockedUntil} END, ARRAY[number],
                CASE WHEN {maxFailures} <= 1 THEN number END
            FROM slot WHERE TRUE
            ON CONFLICT ("Key") DO UPDATE SET
                ("FailedCount", "WindowStartedAt", "LockedUntil", "Reservations", "LockReservation") = (
                SELECT
                    CASE WHEN state.locked THEN attempts."FailedCount"
                         WHEN state.limit_reached THEN 0 ELSE cardinality(candidate.reservations) END,
                    CASE WHEN state.locked OR NOT series.restart THEN attempts."WindowStartedAt" ELSE {now} END,
                    CASE WHEN state.locked THEN attempts."LockedUntil" WHEN state.limit_reached THEN {lockedUntil} END,
                    CASE WHEN state.locked THEN attempts."Reservations" ELSE candidate.reservations END,
                    CASE WHEN state.locked THEN attempts."LockReservation"
                         WHEN state.limit_reached THEN (SELECT number FROM slot) END
                FROM LATERAL (
                    SELECT attempts."LockedUntil" IS NOT NULL OR attempts."WindowStartedAt" <= {windowStart}
                        OR cardinality(attempts."Reservations") = 0 AS restart
                ) AS series
                CROSS JOIN LATERAL (
                    SELECT CASE WHEN series.restart
                             THEN ARRAY[(SELECT number FROM slot)]
                             ELSE array_append(attempts."Reservations", (SELECT number FROM slot)) END AS reservations
                ) AS candidate
                CROSS JOIN LATERAL (
                    SELECT COALESCE(attempts."LockedUntil" > {now}, FALSE) AS locked,
                        cardinality(candidate.reservations) >= {maxFailures} AS limit_reached
                ) AS state
            )
            RETURNING CASE WHEN (SELECT number FROM slot) = ANY("Reservations")
                THEN (SELECT number FROM slot) ELSE 0 END AS "Number", "LockedUntil"
            """).ToListAsync(cancellationToken);

        return result.Single();
    }

    public Task ReleaseAsync(string key, long number, DateTime now, TimeSpan window, bool clearEarlier,
        CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlAsync($"""
            UPDATE "SignInAttempts" AS attempts
            SET ("FailedCount", "LockedUntil", "Reservations", "LockReservation") = (
                SELECT CASE WHEN attempts."LockedUntil" IS NOT NULL
                                  AND attempts."LockReservation" IS DISTINCT FROM {number}
                            THEN 0 ELSE cardinality(remaining.reservations) END,
                    CASE WHEN attempts."LockReservation" IS DISTINCT FROM {number} THEN attempts."LockedUntil" END,
                    remaining.reservations,
                    CASE WHEN attempts."LockReservation" IS DISTINCT FROM {number} THEN attempts."LockReservation" END
                FROM LATERAL (
                    SELECT CASE WHEN {clearEarlier}
                        THEN attempts."Reservations"[(array_position(attempts."Reservations", {number}) + 1):]
                        ELSE array_remove(attempts."Reservations", {number}) END AS reservations
                ) AS remaining
            )
            WHERE attempts."Key" = {key} AND {number} = ANY(attempts."Reservations")
              AND (attempts."LockedUntil" > {now}
                   OR (attempts."LockedUntil" IS NULL AND attempts."WindowStartedAt" > {now - window}))
            """, cancellationToken);

    public Task<int> DeleteStaleAsync(DateTime before, DateTime now, CancellationToken cancellationToken) =>
        dbContext.SignInAttempts
            .Where(a => a.WindowStartedAt < before && (a.LockedUntil == null || a.LockedUntil < now))
            .ExecuteDeleteAsync(cancellationToken);
}
