using Identity.Core.Entities;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.DAL.Repositories;

internal sealed class PostgresTwoFactorDisableRepository(IdentityDbContext dbContext) : ITwoFactorDisableRepository
{
    public Task<TwoFactorDisableRequest?> GetPendingAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.TwoFactorDisableRequests.FirstOrDefaultAsync(
            r => r.UserId == userId && r.State == TwoFactorDisableState.Pending, cancellationToken);

    public Task<TwoFactorDisableRequest?> PeekPendingAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.TwoFactorDisableRequests.AsNoTracking().FirstOrDefaultAsync(
            r => r.UserId == userId && r.State == TwoFactorDisableState.Pending, cancellationToken);

    public Task<TwoFactorDisableRequest?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.TwoFactorDisableRequests.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public void Add(TwoFactorDisableRequest request) => dbContext.TwoFactorDisableRequests.Add(request);

    public void Add(TwoFactorDisableLink link) => dbContext.TwoFactorDisableLinks.Add(link);

    public async Task<DateTime?> LastCancelledAtAsync(Guid userId, CancellationToken cancellationToken) =>
        await dbContext.TwoFactorDisableRequests.AsNoTracking()
            .Where(r => r.UserId == userId && r.State == TwoFactorDisableState.Cancelled)
            .MaxAsync(r => r.CancelledAt, cancellationToken);

    public async Task<IReadOnlyList<DateTime>> CreatedSinceAsync(Guid userId, DateTime since, CancellationToken cancellationToken) =>
        await dbContext.TwoFactorDisableRequests.AsNoTracking()
            .Where(r => r.UserId == userId && r.CreatedAt > since)
            .OrderBy(r => r.CreatedAt)
            .Select(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<DateTime?> LastProofLinkAtAsync(Guid userId, CancellationToken cancellationToken) =>
        await dbContext.TwoFactorDisableLinks.AsNoTracking()
            .Where(l => l.UserId == userId && l.Kind == TwoFactorDisableLinkKind.MailboxProof)
            .MaxAsync(l => (DateTime?)l.CreatedAt, cancellationToken);

    public Task<TwoFactorDisableLink?> PeekLinkByHashAsync(byte[] secretHash, CancellationToken cancellationToken) =>
        dbContext.TwoFactorDisableLinks.AsNoTracking().FirstOrDefaultAsync(l => l.SecretHash == secretHash, cancellationToken);

    public Task<TwoFactorDisableLink?> GetLinkAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.TwoFactorDisableLinks.FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

    public async Task<bool> CancelPendingAsync(Guid userId, string reason, DateTime now, CancellationToken cancellationToken)
    {
        var changed = await dbContext.Database.ExecuteSqlAsync($"""
            UPDATE "TwoFactorDisableRequests"
            SET "State" = 'Cancelled', "CancelledAt" = {now}, "CancelReason" = {reason}
            WHERE "UserId" = {userId} AND "State" = 'Pending'
            """, cancellationToken);
        return changed > 0;
    }

    public async Task<IReadOnlyList<Guid>> GetDueUserIdsAsync(DateTime now, int take, CancellationToken cancellationToken) =>
        await dbContext.TwoFactorDisableRequests.AsNoTracking()
            .Where(r => r.State == TwoFactorDisableState.Pending
                && (r.DeadlineAt <= now
                    || (r.HalfReminderSentAt == null && r.HalfReminderAt <= now)
                    || (r.FinalReminderSentAt == null && r.FinalReminderAt <= now)))
            .OrderBy(r => r.DeadlineAt)
            .Select(r => r.UserId)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task<int> DeleteStaleLinksAsync(DateTime before, CancellationToken cancellationToken) =>
        dbContext.TwoFactorDisableLinks.Where(l => l.ExpiresAt < before || (l.ExpiresAt == null && l.CreatedAt < before))
            .ExecuteDeleteAsync(cancellationToken);
}
