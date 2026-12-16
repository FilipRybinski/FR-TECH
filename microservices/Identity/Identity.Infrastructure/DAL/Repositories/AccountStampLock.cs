using Identity.Core.Entities;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

/// <summary>
/// Locks an account row against a concurrent change for the rest of the current transaction and tells whether the account
/// still has the access stamp the caller decided on (a session start also checks the two-step state, see <see cref="HoldsForSignInAsync"/>). Every writer of a session or a refresh token starts with this, so a
/// change of the account (which renews the stamp and then ends every session) is ordered against it: it either committed
/// first, and the writer is refused, or it waits for the writer, and ends the new session as well.
/// </summary>
internal static class AccountStampLock
{
    public static async Task<bool> HoldsAsync(IdentityDbContext dbContext, Guid userId, Guid accessStamp,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM "Identities" WHERE "Id" = {userId} AND "AccessStamp" = {accessStamp} FOR SHARE
            """).ToListAsync(cancellationToken);
        return rows.Count == 1;
    }

    /// <summary>
    /// Like <see cref="HoldsAsync"/>, and in the same statement the two-step state must still be the one the sign-in was decided
    /// on (<see cref="TwoFactorDecision"/>): switching two-step verification on does not renew the stamp, so it is compared by
    /// its activation time. A change that is committing is waited for and the condition is evaluated on the new row. Used only
    /// to start a session; renewals of existing sessions keep using <see cref="HoldsAsync"/>.
    /// </summary>
    public static async Task<bool> HoldsForSignInAsync(IdentityDbContext dbContext, Guid userId, Guid accessStamp,
        TwoFactorDecision twoFactor, CancellationToken cancellationToken)
    {
        // The column is "timestamp without time zone": the value is sent as such, so no session time zone is involved.
        var enabledAt = twoFactor.EnabledAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Unspecified) : (DateTime?)null;
        var isChecked = twoFactor.IsChecked;
        var rows = await dbContext.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM "Identities"
            WHERE "Id" = {userId} AND "AccessStamp" = {accessStamp}
              AND (NOT {isChecked} OR "TwoFactorEnabledAt" IS NOT DISTINCT FROM {enabledAt}::timestamp)
            FOR SHARE
            """).ToListAsync(cancellationToken);
        return rows.Count == 1;
    }

    /// <summary>
    /// Locks the row for a write (<c>FOR UPDATE</c>) only while the account still has <paramref name="accessStamp"/>; false
    /// (nothing locked) when the stamp changed. The lock is held until the end of the transaction, so a change of the account
    /// that committed first is seen here and one that starts later waits.
    /// </summary>
    public static async Task<bool> LockForUpdateAsync(IdentityDbContext dbContext, Guid userId, Guid accessStamp,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM "Identities" WHERE "Id" = {userId} AND "AccessStamp" = {accessStamp} FOR UPDATE
            """).ToListAsync(cancellationToken);
        return rows.Count == 1;
    }

    /// <summary>Locks the row of an address (<c>FOR UPDATE</c>, deleted accounts too); the id, or null when there is no row.</summary>
    public static async Task<Guid?> LockByEmailAsync(IdentityDbContext dbContext, string email, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM "Identities" WHERE "Email" = {email} FOR UPDATE
            """).ToListAsync(cancellationToken);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>Locks the row by id (<c>FOR UPDATE</c>, deleted accounts too); false when there is no row.</summary>
    public static async Task<bool> LockByIdAsync(IdentityDbContext dbContext, Guid userId, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM "Identities" WHERE "Id" = {userId} FOR UPDATE
            """).ToListAsync(cancellationToken);
        return rows.Count == 1;
    }
}
