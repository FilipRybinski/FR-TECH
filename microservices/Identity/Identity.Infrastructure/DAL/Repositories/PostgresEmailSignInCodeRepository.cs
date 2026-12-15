using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresEmailSignInCodeRepository(IdentityDbContext dbContext) : IEmailSignInCodeRepository
{
    public async Task<bool> TryIssueAsync(Guid userId, Guid requestId, byte[] codeHash, string keyProtected, DateTime now,
        DateTime expiresAt, SignInCodeConfiguration limits, CancellationToken cancellationToken)
    {
        var cooldownStart = now - limits.ResendCooldown;
        var windowStart = now - limits.SendWindow;

        // One row per account. A conflict replaces the code (the previous one stops working) when it is the same request
        // again, or when the cooldown has passed and the account is under its limit for the window.
        var rows = await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO "SignInCodes" ("UserId", "RequestId", "CodeHash", "KeyProtected", "CreatedAt", "ExpiresAt", "Attempts",
                                       "ConsumedAt", "IssuedCount", "IssueWindowStartedAt")
            VALUES ({userId}, {requestId}, {codeHash}, {keyProtected}, {now}, {expiresAt}, 0, NULL, 1, {now})
            ON CONFLICT ("UserId") DO UPDATE SET
                "RequestId" = EXCLUDED."RequestId",
                "CodeHash" = EXCLUDED."CodeHash",
                "KeyProtected" = EXCLUDED."KeyProtected",
                "CreatedAt" = EXCLUDED."CreatedAt",
                "ExpiresAt" = EXCLUDED."ExpiresAt",
                "Attempts" = 0,
                "ConsumedAt" = NULL,
                "IssuedCount" = CASE
                    WHEN "SignInCodes"."RequestId" = {requestId} THEN "SignInCodes"."IssuedCount"
                    WHEN "SignInCodes"."IssueWindowStartedAt" <= {windowStart} THEN 1
                    ELSE "SignInCodes"."IssuedCount" + 1 END,
                "IssueWindowStartedAt" = CASE
                    WHEN "SignInCodes"."RequestId" <> {requestId} AND "SignInCodes"."IssueWindowStartedAt" <= {windowStart} THEN {now}
                    ELSE "SignInCodes"."IssueWindowStartedAt" END
            WHERE ("SignInCodes"."RequestId" = {requestId} AND "SignInCodes"."ConsumedAt" IS NULL)
               OR ("SignInCodes"."RequestId" <> {requestId}
                   AND "SignInCodes"."CreatedAt" <= {cooldownStart}
                   AND ("SignInCodes"."IssueWindowStartedAt" <= {windowStart} OR "SignInCodes"."IssuedCount" < {limits.MaxSendsPerWindow}))
            """, cancellationToken);
        return rows == 1;
    }

    public async Task<EmailSignInCodeSecret?> RegisterAttemptAsync(Guid userId, DateTime now, int maxAttempts,
        CancellationToken cancellationToken)
    {
        // The guess is counted in the same statement that checks the code is still usable, so parallel guesses cannot
        // exceed the limit.
        var rows = await dbContext.Database.SqlQuery<EmailSignInCodeSecret>($"""
            UPDATE "SignInCodes" SET "Attempts" = "Attempts" + 1
            WHERE "UserId" = {userId} AND "ConsumedAt" IS NULL AND "Attempts" < {maxAttempts} AND "ExpiresAt" > {now}
            RETURNING "RequestId", "CodeHash", "KeyProtected"
            """).ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    public async Task<bool> ConsumeAsync(Guid userId, Guid requestId, DateTime now, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.ExecuteSqlAsync($"""
            UPDATE "SignInCodes" SET "ConsumedAt" = {now}
            WHERE "UserId" = {userId} AND "RequestId" = {requestId} AND "ConsumedAt" IS NULL AND "ExpiresAt" > {now}
            """, cancellationToken);
        return rows == 1;
    }

    public Task DeleteForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlAsync($"""DELETE FROM "SignInCodes" WHERE "UserId" = {userId}""", cancellationToken);

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlAsync($"""DELETE FROM "SignInCodes" WHERE "ExpiresAt" < {before}""", cancellationToken);
}
