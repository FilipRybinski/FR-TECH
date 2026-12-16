using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Identity.Application.Services;

namespace Identity.Application.Admin;

/// <summary>
/// Lifts timed blocks that ran out (until now nothing told anyone): each account in its own transaction, with the row locked
/// and the block checked again under the lock, so two runs (or an administrator unblocking at the same moment) give one
/// "resumed" event. Writes "block-expired" to the audit log; the user gets no e-mail (the block had a known end).
/// </summary>
public sealed class ExpiredBlocksLifter(AdminUserChanges changes, IAdminUserRepository repository, IUnitOfWork unitOfWork)
{
    public const int BatchSize = 100;

    /// <summary>Lifts every expired block, a batch at a time; returns how many accounts it lifted.</summary>
    public async Task<int> LiftAsync(CancellationToken cancellationToken)
    {
        var total = 0;
        while (true)
        {
            var (count, full) = await LiftBatchAsync(cancellationToken);
            total += count;
            if (!full || count == 0)
            {
                return total;
            }
        }
    }

    private async Task<(int Lifted, bool Full)> LiftBatchAsync(CancellationToken cancellationToken)
    {
        var ids = await repository.GetExpiredBlocksAsync(changes.Now, BatchSize, cancellationToken);
        var lifted = 0;
        foreach (var id in ids)
        {
            var done = false;
            await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                done = false;
                _Identity user;
                try
                {
                    user = await changes.LoadActiveLockedAsync(id, ct);
                }
                catch (Exception exception) when (exception is UserDeletedException or AdminUserNotFoundException)
                {
                    return;
                }

                var now = changes.Now;
                if (user.BlockedAt is null || user.BlockedUntil is not { } until || until > now)
                {
                    return;
                }

                var ended = until;
                user.Unblock(now);
                await changes.AuditAsync(user.Id, null, AuditActions.BlockExpired, new { until = ended }, ct);
                await changes.PublishAccessChangedAsync(user, ct);
                await changes.PublishSuspendedAsync(user, false, ct);
                await changes.SaveAsync(ct);
                done = true;
            }, cancellationToken);
            if (done)
            {
                lifted++;
            }
        }

        return (lifted, ids.Count == BatchSize);
    }
}
