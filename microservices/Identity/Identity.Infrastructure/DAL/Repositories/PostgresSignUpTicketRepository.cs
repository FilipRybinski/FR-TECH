using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

/// <summary>Every write is one SQL statement with all its conditions, so parallel requests and clicks cannot both win.</summary>
internal sealed class PostgresSignUpTicketRepository(IdentityDbContext dbContext) : ISignUpTicketRepository
{
    public async Task<SignUpTicketIssue> TryIssueAsync(string email, Guid requestId, SignUpMethod method, string language,
        byte[]? codeHash, byte[]? secretHash, DateTime now, TimeSpan lifetime, TimeSpan cooldown, CancellationToken cancellationToken)
    {
        var methodName = method.ToString();
        var expiresAt = now + lifetime;
        var cooldownStart = now - cooldown;

        // A new request replaces the earlier generation only after the cooldown and only when it is a different request.
        var written = await dbContext.Database.SqlQuery<int>($"""
            INSERT INTO "SignUpTickets" AS tickets
                ("Email", "RequestId", "Method", "Language", "CodeHash", "SecretHash", "Attempts", "CreatedAt", "ExpiresAt", "ConsumedAt")
            VALUES ({email}, {requestId}, {methodName}, {language}, {codeHash}, {secretHash}, 0, {now}, {expiresAt}, NULL)
            ON CONFLICT ("Email") DO UPDATE SET
                "RequestId" = EXCLUDED."RequestId", "Method" = EXCLUDED."Method", "Language" = EXCLUDED."Language",
                "CodeHash" = EXCLUDED."CodeHash", "SecretHash" = EXCLUDED."SecretHash", "Attempts" = 0,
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

    public async Task<byte[]?> TryReserveCodeAttemptAsync(string email, Guid requestId, DateTime now, int maxAttempts,
        CancellationToken cancellationToken)
    {
        var hashes = await dbContext.Database.SqlQuery<byte[]>($"""
            UPDATE "SignUpTickets" SET "Attempts" = "Attempts" + 1
            WHERE "Email" = {email} AND "RequestId" = {requestId} AND "Method" = 'Code' AND "ConsumedAt" IS NULL
              AND "ExpiresAt" > {now} AND "Attempts" < {maxAttempts}
            RETURNING "CodeHash" AS "Value"
            """).ToListAsync(cancellationToken);
        return hashes.SingleOrDefault();
    }

    public async Task<bool> TryConsumeAsync(string email, Guid requestId, SignUpMethod method, DateTime now,
        CancellationToken cancellationToken)
    {
        var methodName = method.ToString();
        var updated = await dbContext.Database.ExecuteSqlAsync($"""
            UPDATE "SignUpTickets" SET "ConsumedAt" = {now}
            WHERE "Email" = {email} AND "RequestId" = {requestId} AND "Method" = {methodName}
              AND "ConsumedAt" IS NULL AND "ExpiresAt" > {now}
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
}
