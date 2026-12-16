using Identity.Application.Admin;
using Identity.Core.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Identity.Infrastructure.Admin;

/// <summary>
/// Lifts timed blocks that ran out and tells other services the account is back (see <see cref="ExpiredBlocksLifter"/>).
/// Running it on several instances at once is harmless: each account is re-checked under a row lock.
/// </summary>
internal sealed class ExpiredBlocksService(
    IServiceProvider serviceProvider,
    IOptions<AdministrationConfiguration> options,
    TimeProvider timeProvider,
    ILogger<ExpiredBlocksService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.ExpiredBlocksInterval, timeProvider);
        do
        {
            try
            {
                await using var scope = serviceProvider.CreateAsyncScope();
                var lifted = await scope.ServiceProvider.GetRequiredService<ExpiredBlocksLifter>().LiftAsync(stoppingToken);
                if (lifted > 0)
                {
                    logger.LogInformation("Lifted {Count} expired account blocks", lifted);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Lifting expired blocks failed, next try in {Interval}", options.Value.ExpiredBlocksInterval);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
