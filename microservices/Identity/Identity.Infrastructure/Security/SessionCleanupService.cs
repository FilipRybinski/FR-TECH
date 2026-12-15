using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Identity.Infrastructure.Security;

/// <summary>
/// Hourly clean-up of refresh tokens that stopped working more than <see cref="RefreshTokenConfiguration.Retention"/>
/// ago and of old sign-in failure counts. Harmless on several instances at once (plain deletes).
/// </summary>
internal sealed class SessionCleanupService(
    IServiceProvider serviceProvider,
    IOptions<RefreshTokenConfiguration> options,
    TimeProvider timeProvider,
    ILogger<SessionCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private static readonly TimeSpan AttemptRetention = TimeSpan.FromDays(1);
    private static readonly TimeSpan CodeRetention = TimeSpan.FromDays(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, timeProvider);
        do
        {
            try
            {
                await CleanAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Session clean-up failed, next try in {Interval}", Interval);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task CleanAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await using var scope = serviceProvider.CreateAsyncScope();
        var tokens = await scope.ServiceProvider.GetRequiredService<IRefreshTokenRepository>()
            .DeleteStaleAsync(now - options.Value.Retention, cancellationToken);
        // Ended sessions stay a while (D-U7), then go with their remaining tokens.
        tokens += await scope.ServiceProvider.GetRequiredService<IUserSessionRepository>()
            .DeleteEndedAsync(now - options.Value.SessionRetention, cancellationToken);
        // A browser not seen for as long as its cookie lives can no longer present it (D-U10).
        var browsers = await scope.ServiceProvider.GetRequiredService<IKnownBrowserRepository>()
            .DeleteStaleAsync(now - KnownBrowser.Lifetime, cancellationToken);
        var attempts = await scope.ServiceProvider.GetRequiredService<ISignInAttemptRepository>()
            .DeleteStaleAsync(now - AttemptRetention, now, cancellationToken);
        // The code row retains the account's hourly and daily counters. Expired requests hold only delivery metadata.
        var codes = scope.ServiceProvider.GetRequiredService<IEmailSignInCodeRepository>();
        var signInCodes = await codes.DeleteStaleAsync(now - CodeRetention, cancellationToken)
            + await codes.DeleteExpiredRequestsAsync(now, cancellationToken);
        // Registration tickets and counters hold only an address, a hash and counts: gone two days after they stopped working.
        var signUps = await scope.ServiceProvider.GetRequiredService<ISignUpTicketRepository>()
            .DeleteStaleAsync(now - CodeRetention, cancellationToken)
            + await scope.ServiceProvider.GetRequiredService<ISignUpCounterRepository>()
                .DeleteStaleAsync(now - CodeRetention, cancellationToken);
        if (tokens + attempts + browsers + signInCodes + signUps > 0)
        {
            logger.LogInformation(
                "Removed {Tokens} old refresh tokens, {Browsers} forgotten browsers, {Attempts} old sign-in counts and {Codes} old sign-in codes and {SignUps} old registration records",
                tokens, browsers, attempts, signInCodes, signUps);
        }
    }
}
