using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shared.Core.Configuration;

namespace Shared.Infrastructure.Access;

/// <summary>
/// Fills the registry with the changes of the last token lifetime when the instance starts, so a token made stale
/// before the start is rejected too. Retries until the source answers; until then only live events protect.
/// </summary>
internal sealed class AccessStampSeeder(
    IServiceProvider serviceProvider,
    IAccessStampRegistry registry,
    IOptions<ExternalAuthorizationConfiguration> options,
    TimeProvider timeProvider,
    ILogger<AccessStampSeeder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lifetime = options.Value.TokenLifetime;
        var delay = TimeSpan.FromSeconds(2);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = serviceProvider.CreateAsyncScope();
                var source = scope.ServiceProvider.GetRequiredService<IAccessChangesSource>();
                var changes = await source.GetSinceAsync(timeProvider.GetUtcNow().UtcDateTime - lifetime, stoppingToken);
                foreach (var change in changes)
                {
                    registry.Apply(change);
                }

                logger.LogInformation("Access stamps loaded: {Count} recent access changes", changes.Count);
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Recent access changes could not be loaded, retrying in {Delay}", delay);
                await Task.Delay(delay, timeProvider, stoppingToken);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 60));
            }
        }
    }
}
