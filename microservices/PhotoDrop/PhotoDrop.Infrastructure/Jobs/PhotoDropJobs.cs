using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Infrastructure.DAL.Context;
using Shared.Core.Abstractions;

namespace PhotoDrop.Infrastructure.Jobs;

/// <summary>
/// Postgres advisory lock on its own connection: with several instances each job runs on one of them at a time
/// (a skipped round is fine, the next tick does the work).
/// </summary>
internal sealed class PostgresSingleInstanceLock(PhotoDropDbContext db) : ISingleInstanceLock
{
    public async Task<bool> RunExclusiveAsync(string name, Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        var key = BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes($"photodrop:{name}")), 0);
        await using (var take = new NpgsqlCommand("SELECT pg_try_advisory_lock(@key)", connection))
        {
            take.Parameters.AddWithValue("key", key);
            if (await take.ExecuteScalarAsync(cancellationToken) is not true)
            {
                return false;
            }
        }

        try
        {
            await work(cancellationToken);
            return true;
        }
        finally
        {
            await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection);
            release.Parameters.AddWithValue("key", key);
            await release.ExecuteScalarAsync(CancellationToken.None);
        }
    }
}

/// <summary>One periodic job of § 4.1: a command run in its own scope under the job's lock.</summary>
internal sealed class PhotoDropJob<TCommand>(
    IServiceProvider serviceProvider,
    TimeProvider timeProvider,
    Func<JobsConfiguration, TimeSpan> interval,
    IOptions<PhotoDropConfiguration> options,
    ILogger<PhotoDropJob<TCommand>> logger) : BackgroundService where TCommand : class, ICommand, new()
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Jobs.Enabled)
        {
            return;
        }

        var period = interval(options.Value.Jobs);
        try
        {
            await Task.Delay(StartupDelay, timeProvider, stoppingToken);
            using var timer = new PeriodicTimer(period, timeProvider);
            do
            {
                await RunOnceAsync(stoppingToken);
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = serviceProvider.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<TCommand>>();
            var exclusive = scope.ServiceProvider.GetRequiredService<ISingleInstanceLock>();
            await exclusive.RunExclusiveAsync(typeof(TCommand).Name, ct => handler.HandleAsync(new TCommand(), ct), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "PhotoDrop job {Job} failed", typeof(TCommand).Name);
        }
    }
}

internal static class JobsExtensions
{
    public static IServiceCollection AddPhotoDropJobs(this IServiceCollection services)
    {
        services.AddScoped<ISingleInstanceLock, PostgresSingleInstanceLock>();
        Add<AutoCloseEvents>(services, j => j.AutoCloseInterval);
        Add<SendEndReminders>(services, j => j.EndReminderInterval);
        Add<ForgetEndedTokens>(services, j => j.TokenCleanupInterval);
        Add<ExpireStaleUploads>(services, j => j.UploadCleanupInterval);
        Add<PurgePendingConnections>(services, j => j.PendingCleanupInterval);
        Add<NotifyOwners>(services, j => j.NotificationInterval);
        Add<CheckConnectionsHealth>(services, j => j.HealthCheckInterval);
        return services;
    }

    private static void Add<TCommand>(IServiceCollection services, Func<JobsConfiguration, TimeSpan> interval)
        where TCommand : class, ICommand, new() =>
        services.AddSingleton<IHostedService>(sp => ActivatorUtilities.CreateInstance<PhotoDropJob<TCommand>>(sp, interval));
}
