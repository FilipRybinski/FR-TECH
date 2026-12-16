using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

/// <summary>Every write is one SQL statement with all its conditions, so parallel requests and clicks cannot both win.</summary>
internal sealed class PostgresSignUpTicketRepository(IdentityDbContext dbContext) : ISignUpTicketRepository
{
    public async Task<SignUpTicketIssue> TryIssueAsync(string email, Guid requestId, SignUpMethod method, string language,
        DateTime now, TimeSpan lifetime, TimeSpan cooldown, CancellationToken cancellationToken)
    {
        var methodName = method.ToString();
        var expiresAt = now + lifetime;
        var cooldownStart = now - cooldown;

        // A new request replaces the earlier generation only after the cooldown and only when it is a different request.
        var written = await dbContext.Database.SqlQuery<int>($"""
            INSERT INTO "SignUpTickets" AS tickets
                ("Email", "RequestId", "Method", "Language", "CodeHash", "KeyProtected", "SecretHash", "Attempts", "CreatedAt", "ExpiresAt", "ConsumedAt")
            VALUES ({email}, {requestId}, {methodName}, {language}, NULL, NULL, NULL, 0, {now}, {expiresAt}, NULL)
            ON CONFLICT ("Email") DO UPDATE SET
                "RequestId" = EXCLUDED."RequestId", "Method" = EXCLUDED."Method", "Language" = EXCLUDED."Language",
                "CodeHash" = NULL, "KeyProtected" = NULL, "SecretHash" = NULL, "Attempts" = 0,
                "CreatedAt" = EXCLUDED."CreatedAt", "ExpiresAt" = EXCLUDED."ExpiresAt", "ConsumedAt" = NULL
            WHERE tickets."RequestId" <> EXCLUDED."RequestId" AND tickets."CreatedAt" <= {cooldownStart}
            RETURNING 1 AS "Value"
            """).ToListAsync(cancellationToken);
        if (written.Count == 1)
        {
            return SignUpTicketIssue.Issued;
        }

        var current = await dbContext.SignUpTickets.AsNoTracking()
            .Where(t => t.Email == email).Select(t => t.RequestId).SingleOrDefaultAsync(cancellationToken);
        return current == requestId ? SignUpTicketIssue.Repeated : SignUpTicketIssue.TooSoon;
    }

    public async Task<SignUpIssued?> TryIssueCodeAsync(Guid requestId, byte[] codeHash, string keyProtected, DateTime now,
        CancellationToken cancellationToken)
    {
        var issued = await dbContext.Database.SqlQuery<IssuedRow>($"""
            UPDATE "SignUpTickets" SET "CodeHash" = {codeHash}, "KeyProtected" = {keyProtected}
            WHERE "RequestId" = {requestId} AND "Method" = 'Code' AND "ConsumedAt" IS NULL AND "ExpiresAt" > {now}
            RETURNING "Email", "Language"
            """).ToListAsync(cancellationToken);
        return issued.SingleOrDefault() is { } row ? new SignUpIssued(row.Email, row.Language) : null;
    }

    public async Task<SignUpIssued?> TryIssueLinkAsync(Guid requestId, byte[] secretHash, DateTime now, TimeSpan maxAge,
        TimeSpan linkLifetime, CancellationToken cancellationToken)
    {
        var oldest = now - maxAge;
        var expiresAt = now + linkLifetime;
        var issued = await dbContext.Database.SqlQuery<IssuedRow>($"""
            UPDATE "SignUpTickets" SET "SecretHash" = {secretHash}, "ExpiresAt" = {expiresAt}
            WHERE "RequestId" = {requestId} AND "Method" = 'Link' AND "ConsumedAt" IS NULL AND "ExpiresAt" > {now}
              AND "CreatedAt" >= {oldest}
            RETURNING "Email", "Language"
            """).ToListAsync(cancellationToken);
        return issued.SingleOrDefault() is { } row ? new SignUpIssued(row.Email, row.Language) : null;
    }

    public async Task<SignUpCodeSecret?> TryReserveCodeAttemptAsync(string email, Guid requestId, DateTime now, int maxAttempts,
        CancellationToken cancellationToken)
    {
        var secrets = await dbContext.Database.SqlQuery<CodeRow>($"""
            UPDATE "SignUpTickets" SET "Attempts" = "Attempts" + 1
            WHERE "Email" = {email} AND "RequestId" = {requestId} AND "Method" = 'Code' AND "ConsumedAt" IS NULL
              AND "CodeHash" IS NOT NULL AND "ExpiresAt" > {now} AND "Attempts" < {maxAttempts}
            RETURNING "CodeHash", "KeyProtected"
            """).ToListAsync(cancellationToken);
        return secrets.SingleOrDefault() is { } row ? new SignUpCodeSecret(row.CodeHash, row.KeyProtected) : null;
    }

    public async Task<CombinedCodeSecret?> TryReserveCombinedCodeAttemptAsync(Guid userId, Guid accessStamp, string ticketEmail,
        DateTime now, int maxAccountAttempts, int maxTicketAttempts, CancellationToken cancellationToken)
    {
        // Both updates run in every case; the keys decide which one can match (at most one row is written).
        var rows = await dbContext.Database.SqlQuery<CombinedRow>($"""
            WITH account AS (
                UPDATE "SignInCodes" AS c SET "Attempts" = c."Attempts" + 1
                FROM "Identities" AS u
                WHERE c."UserId" = {userId} AND u."Id" = c."UserId" AND u."AccessStamp" = {accessStamp} AND c."AccessStamp" = {accessStamp}
                  AND c."ConsumedAt" IS NULL AND c."Attempts" < {maxAccountAttempts} AND c."ExpiresAt" > {now}
                RETURNING c."RequestId", c."CodeHash", c."KeyProtected"),
            ticket AS (
                UPDATE "SignUpTickets" SET "Attempts" = "Attempts" + 1
                WHERE "Email" = {ticketEmail} AND "Method" = 'Code' AND "ConsumedAt" IS NULL
                  AND "CodeHash" IS NOT NULL AND "ExpiresAt" > {now} AND "Attempts" < {maxTicketAttempts}
                RETURNING "RequestId", "CodeHash", "KeyProtected")
            SELECT 'account' AS "Source", "RequestId", "CodeHash", "KeyProtected" FROM account
            UNION ALL
            SELECT 'ticket' AS "Source", "RequestId", "CodeHash", "KeyProtected" FROM ticket
            """).ToListAsync(cancellationToken);
        return rows.SingleOrDefault() is { } row ? new CombinedCodeSecret(row.Source, row.RequestId, row.CodeHash, row.KeyProtected) : null;
    }

    public async Task<bool> TryConsumeAsync(string email, Guid requestId, SignUpMethod method, int maxAttempts, DateTime now,
        CancellationToken cancellationToken)
    {
        var methodName = method.ToString();
        var updated = await dbContext.Database.ExecuteSqlAsync($"""
            UPDATE "SignUpTickets" SET "ConsumedAt" = {now}
            WHERE "Email" = {email} AND "RequestId" = {requestId} AND "Method" = {methodName}
              AND "ConsumedAt" IS NULL AND "ExpiresAt" > {now}
              AND ("CodeHash" IS NOT NULL OR "SecretHash" IS NOT NULL)
              AND ("Method" <> 'Code' OR "Attempts" <= {maxAttempts})
            """, cancellationToken);
        return updated == 1;
    }

    public async Task<SignUpLinkClaim?> TryConsumeLinkAsync(byte[] secretHash, DateTime now, CancellationToken cancellationToken)
    {
        var claimed = await dbContext.Database.SqlQuery<LinkRow>($"""
            UPDATE "SignUpTickets" SET "ConsumedAt" = {now}
            WHERE "SecretHash" = {secretHash} AND "Method" = 'Link' AND "ConsumedAt" IS NULL AND "ExpiresAt" > {now}
            RETURNING "Email", "Language", "RequestId"
            """).ToListAsync(cancellationToken);
        return claimed.SingleOrDefault() is { } row ? new SignUpLinkClaim(row.Email, row.Language, row.RequestId) : null;
    }

    public Task<SignUpTicket?> GetAsync(string email, CancellationToken cancellationToken) =>
        dbContext.SignUpTickets.AsNoTracking().SingleOrDefaultAsync(t => t.Email == email, cancellationToken);

    public Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.SignUpTickets.Where(t => t.ExpiresAt < before).ExecuteDeleteAsync(cancellationToken);

    private sealed record LinkRow(string Email, string Language, Guid RequestId);

    private sealed record IssuedRow(string Email, string Language);

    private sealed record CombinedRow(string Source, Guid RequestId, byte[] CodeHash, string KeyProtected);

    private sealed record CodeRow(byte[] CodeHash, string KeyProtected);
}
