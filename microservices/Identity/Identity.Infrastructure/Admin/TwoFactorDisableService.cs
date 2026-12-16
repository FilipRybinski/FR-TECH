using Identity.Application.Account;
using Identity.Core.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Identity.Infrastructure.Admin;

/// <summary>Runs <see cref="TwoFactorDisableExecutor"/> on a timer; several instances at once are harmless (row locks).</summary>
internal sealed class TwoFactorDisableService(
    IServiceProvider serviceProvider,
    IOptions<TwoFactorDisableConfiguration> options,
    TimeProvider timeProvider,
    ILogger<TwoFactorDisableService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.ExecutorInterval, timeProvider);
        do
        {
            try
            {
                await using var scope = serviceProvider.CreateAsyncScope();
                var touched = await scope.ServiceProvider.GetRequiredService<TwoFactorDisableExecutor>().RunAsync(stoppingToken);
                if (touched > 0)
                {
                    logger.LogInformation("Two-step switch-off: {Count} accounts handled", touched);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Two-step switch-off run failed, next try in {Interval}", options.Value.ExecutorInterval);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
