using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresUserSessionRepository(
    IdentityDbContext dbContext,
    IKnownBrowserRepository browsers,
    ILogger<PostgresUserSessionRepository> logger)
    : IUserSessionRepository
{
    public async Task StartAsync(UserSession session, RefreshToken token, Guid accessStamp, TwoFactorDecision twoFactor, string browserHash,
        bool firstSignIn, bool secondStepVerified, string? trustLabel, Func<CancellationToken, Task> onNewBrowser,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // Before anything is written: the account row is locked FOR SHARE with the stamp and the two-step state the sign-in saw. A change of the
        // account (an address change, a new password, a block) that commits first leaves no row, so no session starts; one
        // that is still open waits for this transaction, and the revocation of sessions it runs afterwards covers this one.
        if (!await AccountStampLock.HoldsForSignInAsync(dbContext, session.UserId, accessStamp, twoFactor, cancellationToken))
        {
            throw new AccountChangedException();
        }

        var now = session.CreatedAt;
        // The first sign-in an account ever had (D-A2) only remembers the browser: no alert and no slot of the limit.
        // A forgotten browser alerts when it signs in again.
        if (await browsers.RememberAsync(session.UserId, browserHash, now, cancellationToken) && !firstSignIn)
        {
            if (await TakeAlertSlotAsync(session.UserId, now, cancellationToken))
            {
                await onNewBrowser(cancellationToken);
            }
            else
            {
                // Over the limit of alerts per account (D-A3): no e-mail, and the browser stays unknown, so the next
                // sign-in from it alerts again once the window has passed.
                await dbContext.Database.ExecuteSqlAsync($"""
                    DELETE FROM "KnownBrowsers" WHERE "UserId" = {session.UserId} AND "BrowserHash" = {browserHash}
                    """, cancellationToken);
                logger.LogWarning("New sign-in alert of user {UserId} skipped: {Max} alerts in {Window} already sent",
                    session.UserId, SignInAlertLimit.MaxAlerts, SignInAlertLimit.Window);
            }
        }

        // D1: only a verified SECOND step (authenticator or backup code) trusts the browser, in the same transaction as the session.
        if (secondStepVerified)
        {
            await browsers.TrustAsync(session.UserId, browserHash, trustLabel, now, cancellationToken);

            // D1 (W2): a sign-in that verified the second step cancels a waiting request to switch two-step verification off,
            // in the same transaction as the session (a password or an e-mailed code alone never gets here).
            await dbContext.Database.ExecuteSqlAsync($"""
                UPDATE "TwoFactorDisableRequests"
                SET "State" = 'Cancelled', "CancelledAt" = {now}, "CancelReason" = {TwoFactorDisableRequest.Reasons.SecondStep}
                WHERE "UserId" = {session.UserId} AND "State" = 'Pending'
                """, cancellationToken);
        }

        dbContext.UserSessions.Add(session);
        dbContext.RefreshTokens.Add(token);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Counts one more alert for the account in a single statement (the row lock serialises parallel sign-ins): true while
    /// the account is under <see cref="SignInAlertLimit.MaxAlerts"/> in the current window, false when the limit stopped it.
    /// </summary>
    private async Task<bool> TakeAlertSlotAsync(Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        var windowStart = now - SignInAlertLimit.Window;
        var max = SignInAlertLimit.MaxAlerts;
        var taken = await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO "SignInAlertLimits" ("UserId", "WindowStartedAt", "SentCount")
            VALUES ({userId}, {now}, 1)
            ON CONFLICT ("UserId") DO UPDATE SET
                "WindowStartedAt" = CASE WHEN "SignInAlertLimits"."WindowStartedAt" <= {windowStart}
                    THEN {now} ELSE "SignInAlertLimits"."WindowStartedAt" END,
                "SentCount" = CASE WHEN "SignInAlertLimits"."WindowStartedAt" <= {windowStart}
                    THEN 1 ELSE "SignInAlertLimits"."SentCount" + 1 END
            WHERE "SignInAlertLimits"."WindowStartedAt" <= {windowStart} OR "SignInAlertLimits"."SentCount" < {max}
            """, cancellationToken);
        return taken == 1;
    }

    public async Task<IReadOnlyList<UserSession>> GetActiveAsync(Guid userId, DateTime now, CancellationToken cancellationToken) =>
        await Active(now).AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.LastSeenAt)
            .ToListAsync(cancellationToken);

    public Task<bool> IsActiveAsync(Guid sessionId, DateTime now, CancellationToken cancellationToken) =>
        Active(now).AnyAsync(s => s.Id == sessionId, cancellationToken);

    public Task TouchAsync(Guid sessionId, DateTime now, TimeSpan resolution, CancellationToken cancellationToken)
    {
        var threshold = now - resolution;
        return dbContext.UserSessions
            .Where(s => s.Id == sessionId && s.LastSeenAt < threshold)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt, now), cancellationToken);
    }

    public async Task<bool> RevokeAsync(Guid userId, Guid sessionId, DateTime now, CancellationToken cancellationToken)
    {
        var revoked = await Active(now)
            .Where(s => s.Id == sessionId && s.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);
        await dbContext.RefreshTokens
            .Where(t => t.FamilyId == sessionId && t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
        return revoked == 1;
    }

    public async Task<int> RevokeAllAsync(Guid userId, Guid? keepSessionId, string? keepBrowserHash, DateTime now,
        CancellationToken cancellationToken)
    {
        var revoked = await Active(now)
            .Where(s => s.UserId == userId && s.Id != keepSessionId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);
        await dbContext.RefreshTokens
            .Where(t => t.UserId == userId && t.FamilyId != keepSessionId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
        // Ending sessions also ends the trust in the browsers they came from (D-A2): a browser an intruder signed in from
        // alerts again. The browser of this request stays known when its session stays.
        await dbContext.KnownBrowsers
            .Where(b => b.UserId == userId && b.BrowserHash != keepBrowserHash)
            .ExecuteDeleteAsync(cancellationToken);
        return revoked;
    }

    public Task ClearTrustAsync(Guid userId, CancellationToken cancellationToken) => browsers.ClearTrustAsync(userId, cancellationToken);

    public Task<int> DeleteEndedAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.UserSessions
            .Where(s => s.EndsAt < before || s.RevokedAt < before)
            .ExecuteDeleteAsync(cancellationToken);

    /// <summary>Not revoked, not past its end, and with a refresh token that still renews it.</summary>
    private IQueryable<UserSession> Active(DateTime now) =>
        dbContext.UserSessions.Where(s => s.RevokedAt == null && s.EndsAt > now
            && dbContext.RefreshTokens.Any(t => t.FamilyId == s.Id && t.RevokedAt == null && t.ExpiresAt > now));
}
