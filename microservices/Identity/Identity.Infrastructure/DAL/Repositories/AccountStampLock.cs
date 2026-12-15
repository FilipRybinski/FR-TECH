using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

/// <summary>
/// Locks an account row against a concurrent change for the rest of the current transaction and tells whether the account
/// still has the access stamp the caller decided on. Every writer of a session or a refresh token starts with this, so a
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
}
