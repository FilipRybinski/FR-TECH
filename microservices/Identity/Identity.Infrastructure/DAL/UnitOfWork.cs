using Identity.Application.Services;
using Identity.Infrastructure.DAL.Context;

namespace Identity.Infrastructure.DAL;

internal sealed class UnitOfWork(IdentityDbContext dbContext) : IUnitOfWork
{
    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);

    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is not null)
        {
            await work(cancellationToken);
            return;
        }

        // No retrying execution strategy is configured, and none may be: the work calls ActionTokens,
        // which must not run twice for one request.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await work(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> TryExecuteInTransactionAsync(Func<CancellationToken, Task<bool>> work, CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is { } outer)
        {
            const string savepoint = "conditional_write";
            await outer.CreateSavepointAsync(savepoint, cancellationToken);
            var done = await work(cancellationToken);
            if (!done) await outer.RollbackToSavepointAsync(savepoint, cancellationToken);
            await outer.ReleaseSavepointAsync(savepoint, cancellationToken);
            return done;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var accepted = await work(cancellationToken);
        if (accepted) await transaction.CommitAsync(cancellationToken);
        return accepted;
    }
}
