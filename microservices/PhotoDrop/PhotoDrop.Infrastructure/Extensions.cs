using Shared.Infrastructure.Documentation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.Repositories;
using PhotoDrop.Core.Resources;
using PhotoDrop.Core.Storage;
using PhotoDrop.Infrastructure.Caching;
using PhotoDrop.Infrastructure.DAL;
using PhotoDrop.Infrastructure.DAL.Context;
using PhotoDrop.Infrastructure.DAL.Repositories;
using PhotoDrop.Infrastructure.Jobs;
using PhotoDrop.Infrastructure.Messaging;
using PhotoDrop.Infrastructure.Security;
using PhotoDrop.Infrastructure.Storage;
using Shared.Infrastructure;
using Shared.Infrastructure.Access;
using Shared.Infrastructure.DAL;
using Shared.Infrastructure.Localization;
using StackExchange.Redis;

namespace PhotoDrop.Infrastructure;

public static class Extensions
{
    public static IServiceCollection AddPhotoDropInfrastructure(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.Configure<PhotoDropConfiguration>(configuration.GetSection(nameof(PhotoDropConfiguration)));
        var settings = configuration.GetSection(nameof(PhotoDropConfiguration)).Get<PhotoDropConfiguration>() ?? new PhotoDropConfiguration();

        services.RegisterPostgres<PhotoDropDbContext>(configuration);
        services.AddRuntimeHostedService<DatabaseInitializer>();
        services.AddScoped<IPhotoEventRepository, PostgresPhotoEventRepository>();
        services.AddScoped<IPendingConnectionRepository, PostgresPendingConnectionRepository>();

        services.AddSingleton<ITokenProtector, AesGcmTokenProtector>();
        if (string.IsNullOrWhiteSpace(settings.RedisConnectionString))
        {
            // One instance only: OAuth states, upload state and rate limits are not shared.
            services.AddSingleton<IPhotoDropCache, MemoryPhotoDropCache>();
        }
        else
        {
            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(settings.RedisConnectionString));
            services.AddSingleton<IPhotoDropCache, RedisPhotoDropCache>();
        }

        services.AddHttpClient(StorageProviders.HttpClientName, client => client.Timeout = TimeSpan.FromMinutes(5))
            // Redirects are followed by hand where needed, so the Bearer token never reaches a host nobody checked.
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        if (environment.IsDevelopment())
        {
            services.AddSingleton(sp => new FakeStorageStore(sp.GetRequiredService<IOptions<PhotoDropConfiguration>>().Value));
        }

        services.AddScoped<IStorageProviders, StorageProviders>();

        services.AddMessaging(configuration);
        services.AddPhotoDropJobs();
        services.AddSharedInfrastructure(configuration);
        // Session tokens made stale by a block, role or module access change are refused at once (decision D2).
        services.AddAccessRevocation();
        services.AddMessages(PhotoDropMessages.ResourceManager);
        return services;
    }
}

internal sealed class DatabaseInitializer(IServiceProvider serviceProvider) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<PhotoDropDbContext>();
        await context.Database.MigrateAsync(cancellationToken);
        await PhotoDropSchemaCheck.EnsureAsync(context, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
