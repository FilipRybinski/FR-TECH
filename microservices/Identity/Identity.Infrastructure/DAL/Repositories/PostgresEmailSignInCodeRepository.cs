using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresEmailSignInCodeRepository(IdentityDbContext dbContext) : IEmailSignInCodeRepository
{
    public void AddRequest(EmailSignInCodeRequest request) => dbContext.SignInCodeRequests.Add(request);

    public async Task<bool> TryBindRequestAsync(Guid requestId, string email, Guid userId, Guid accessStamp, DateTime now,
        CancellationToken cancellationToken) =>
        await dbContext.SignInCodeRequests
            .Where(request => request.Id == requestId && request.Email == email && request.ExpiresAt > now && request.UserId == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(request => request.UserId, userId)
                .SetProperty(request => request.AccessStamp, accessStamp), cancellationToken) == 1;

    public Task<EmailSignInCodeRequest?> GetPendingRequestAsync(Guid requestId, Guid userId, DateTime now,
        CancellationToken cancellationToken) =>
        dbContext.SignInCodeRequests.AsNoTracking().SingleOrDefaultAsync(
            request => request.Id == requestId && request.UserId == userId && request.ExpiresAt > now && request.IssuedAt == null,
            cancellationToken);

    public async Task<bool> TryIssueAsync(Guid userId, Guid accessStamp, Guid requestId, byte[] codeHash, string keyProtected, DateTime now,
        SignInCodeConfiguration limits, CancellationToken cancellationToken)
    {
        var cooldownStart = now - limits.ResendCooldown;
        var windowStart = now - limits.SendWindow;
        var dayStart = now - limits.SendDayWindow;

        // Claim the request once, even when the cooldown or a send limit prevents issuing a code. The account lock
        // orders issuance against a concurrent account change. The request supplies the deadline for the new code.
        var rows = await dbContext.Database.ExecuteSqlAsync($"""
            WITH account AS MATERIALIZED (
                SELECT "Id" FROM "Identities" WHERE "Id" = {userId} AND "AccessStamp" = {accessStamp} FOR SHARE
            ), claimed AS (
                UPDATE "SignInCodeRequests" AS request SET "IssuedAt" = {now}
                FROM account
                WHERE request."Id" = {requestId} AND request."UserId" = account."Id"
                    AND request."AccessStamp" = {accessStamp} AND request."IssuedAt" IS NULL AND request."ExpiresAt" > {now}
                RETURNING request."ExpiresAt"
            )
            INSERT INTO "SignInCodes" ("UserId", "RequestId", "CodeHash", "KeyProtected", "CreatedAt", "ExpiresAt", "Attempts",
                                       "ConsumedAt", "IssuedCount", "IssueWindowStartedAt", "AccessStamp", "DailyCount", "DailyWindowStartedAt")
            SELECT {userId}, {requestId}, {codeHash}, {keyProtected}, {now}, claimed."ExpiresAt", 0, NULL, 1, {now}, {accessStamp}, 1, {now}
            FROM claimed WHERE TRUE
            ON CONFLICT ("UserId") DO UPDATE SET
                "RequestId" = EXCLUDED."RequestId",
                "CodeHash" = EXCLUDED."CodeHash",
                "KeyProtected" = EXCLUDED."KeyProtected",
                "CreatedAt" = EXCLUDED."CreatedAt",
                "ExpiresAt" = EXCLUDED."ExpiresAt",
                "Attempts" = 0,
                "ConsumedAt" = NULL,
                "AccessStamp" = EXCLUDED."AccessStamp",
                "DailyCount" = CASE WHEN "SignInCodes"."DailyWindowStartedAt" <= {dayStart} THEN 1
                    ELSE "SignInCodes"."DailyCount" + 1 END,
                "DailyWindowStartedAt" = CASE
                    WHEN "SignInCodes"."DailyWindowStartedAt" <= {dayStart} THEN {now}
                    ELSE "SignInCodes"."DailyWindowStartedAt" END,
                "IssuedCount" = CASE WHEN "SignInCodes"."IssueWindowStartedAt" <= {windowStart} THEN 1
                    ELSE "SignInCodes"."IssuedCount" + 1 END,
                "IssueWindowStartedAt" = CASE
                    WHEN "SignInCodes"."IssueWindowStartedAt" <= {windowStart} THEN {now}
                    ELSE "SignInCodes"."IssueWindowStartedAt" END
            WHERE "SignInCodes"."CreatedAt" <= {cooldownStart}
              AND ("SignInCodes"."IssueWindowStartedAt" <= {windowStart} OR "SignInCodes"."IssuedCount" < {limits.MaxSendsPerWindow})
              AND ("SignInCodes"."DailyWindowStartedAt" <= {dayStart} OR "SignInCodes"."DailyCount" < {limits.MaxSendsPerDay})
            """, cancellationToken);
        return rows == 1;
    }

    public async Task<EmailSignInCodeSecret?> RegisterAttemptAsync(Guid userId, Guid accessStamp, DateTime now, int maxAttempts,
        CancellationToken cancellationToken)
    {
        // The guess is counted in the same statement that checks the code is still usable and made for the account as it
        // is now, so parallel guesses cannot exceed the limit and a code of an older account state is never read.
        var rows = await dbContext.Database.SqlQuery<EmailSignInCodeSecret>($"""
            UPDATE "SignInCodes" AS c SET "Attempts" = c."Attempts" + 1
            FROM "Identities" AS u
            WHERE c."UserId" = {userId} AND u."Id" = c."UserId" AND u."AccessStamp" = {accessStamp} AND c."AccessStamp" = {accessStamp}
              AND c."ConsumedAt" IS NULL AND c."Attempts" < {maxAttempts} AND c."ExpiresAt" > {now}
            RETURNING c."RequestId", c."CodeHash", c."KeyProtected"
            """).ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    public async Task<bool> ConsumeAsync(Guid userId, Guid accessStamp, Guid requestId, DateTime now,
        CancellationToken cancellationToken)
    {
        // The account row is locked FOR SHARE with the stamp the caller saw: an address change that commits first makes this
        // update find nothing, one that is still open waits until the code is used up, and then ends every session itself.
        var rows = await dbContext.Database.ExecuteSqlAsync($"""
            UPDATE "SignInCodes" AS c SET "ConsumedAt" = {now}
            FROM (SELECT "Id" FROM "Identities" WHERE "Id" = {userId} AND "AccessStamp" = {accessStamp} FOR SHARE) AS account
            WHERE c."UserId" = account."Id" AND c."RequestId" = {requestId} AND c."AccessStamp" = {accessStamp}
              AND c."ConsumedAt" IS NULL AND c."ExpiresAt" > {now}
            """, cancellationToken);
        return rows == 1;
    }

    public Task DeleteForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlAsync($"""DELETE FROM "SignInCodes" WHERE "UserId" = {userId}""", cancellationToken);

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.Database.ExecuteSqlAsync($"""DELETE FROM "SignInCodes" WHERE "ExpiresAt" < {before}""", cancellationToken);

    public Task<int> DeleteExpiredRequestsAsync(DateTime now, CancellationToken cancellationToken) =>
        dbContext.SignInCodeRequests.Where(request => request.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
}
