using Identity.Contracts;
using Identity.Core.Configuration;
using Identity.Core.Repositories;
using Identity.Infrastructure.DAL.Context;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Identity.Infrastructure.Admin;

/// <summary>
/// Removes accounts deleted longer than <see cref="AdministrationConfiguration.DeletedAccountRetention"/> ago (decision D3)
/// and tells other services through <see cref="UserDeleted"/>; the message is saved in the same transaction as the removal.
/// Running it on several instances at once is harmless: the delete only takes rows that are still there.
/// </summary>
internal sealed class DeletedAccountsPurgeService(
    IServiceProvider serviceProvider,
    IOptions<AdministrationConfiguration> options,
    TimeProvider timeProvider,
    ILogger<DeletedAccountsPurgeService> logger) : BackgroundService
{
    private const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.PurgeInterval, timeProvider);
        do
        {
            try
            {
                await PurgeAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Purging deleted accounts failed, next try in {Interval}", options.Value.PurgeInterval);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task PurgeAsync(CancellationToken cancellationToken)
    {
        var cutoff = timeProvider.GetUtcNow().UtcDateTime - options.Value.DeletedAccountRetention;
        while (true)
        {
            await using var scope = serviceProvider.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IAdminUserRepository>();
            var ids = await repository.GetDeletedBeforeAsync(cutoff, BatchSize, cancellationToken);
            if (ids.Count == 0)
            {
                return;
            }

            var dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var publisher = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            var removed = await repository.PurgeAsync(ids, cancellationToken);
            foreach (var id in ids)
            {
                await publisher.Publish(new UserDeleted(id), cancellationToken);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            logger.LogInformation("Removed {Count} accounts deleted before {Cutoff:O}", removed, cutoff);

            if (ids.Count < BatchSize)
            {
                return;
            }
        }
    }
}
