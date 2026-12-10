using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notification.Contracts;
using PhotoDrop.Application.Abstractions;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Infrastructure.DAL.Context;
using Shared.Core.Abstractions;
using Shared.Core.Configuration;
using Shared.Infrastructure;
using Shared.Infrastructure.Access;
using AccessRevocation = Shared.Infrastructure.Access.Extensions;
using UserDeleted = global::Identity.Contracts.UserDeleted;
using UserAccountSuspended = global::Identity.Contracts.UserAccountSuspended;

namespace PhotoDrop.Infrastructure.Messaging;

/// <summary>Owner notifications go to Notification through the EF outbox: written with the job's SaveChanges.</summary>
internal sealed class OwnerNotifier(IPublishEndpoint publishEndpoint) : IOwnerNotifier
{
    public Task NotifyAsync(Guid ownerUserId, string title, string text, string? link, CancellationToken cancellationToken) =>
        publishEndpoint.Publish(new SendUserNotification(Guid.CreateVersion7(), ownerUserId, title, text, link), cancellationToken);
}

/// <summary>Identity removed an account for good: its cloud tokens (revoked), events and uploads go. Idempotent.</summary>
internal sealed class UserDeletedConsumer(ICommandHandler<DeleteOwnerData> handler, ILogger<UserDeletedConsumer> logger)
    : IConsumer<UserDeleted>
{
    public async Task Consume(ConsumeContext<UserDeleted> context)
    {
        await handler.HandleAsync(new DeleteOwnerData(context.Message.UserId), context.CancellationToken);
        logger.LogInformation("Photo collections of removed user {UserId} deleted", context.Message.UserId);
    }
}

/// <summary>The owner deactivated, deleted or restored their account: guest pages close or open again (D-U8).</summary>
internal sealed class UserAccountSuspendedConsumer(ICommandHandler<SetOwnerSuspended> handler) : IConsumer<UserAccountSuspended>
{
    public Task Consume(ConsumeContext<UserAccountSuspended> context) =>
        handler.HandleAsync(new SetOwnerSuspended(context.Message.UserId, context.Message.Suspended, context.Message.ChangedAt),
            context.CancellationToken);
}

internal static class MessagingExtensions
{
    private const string EndpointPrefix = "photodrop";

    /// <summary>MassTransit on RabbitMQ (in memory when <c>RabbitMqConfiguration.Host</c> is empty), EF outbox and inbox.</summary>
    public static IServiceCollection AddMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RabbitMqConfiguration>(configuration.GetSection(nameof(RabbitMqConfiguration)));
        var rabbitMq = configuration.GetOptions<RabbitMqConfiguration>(nameof(RabbitMqConfiguration));
        var accessEndpoint = AccessRevocation.AccessRevocationEndpointName(EndpointPrefix);
        services.AddScoped<IOwnerNotifier, OwnerNotifier>();

        services.AddMassTransit(config =>
        {
            config.SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter(EndpointPrefix, false));
            config.AddConsumer<UserDeletedConsumer>();
            config.AddConsumer<UserAccountSuspendedConsumer>();
            config.AddAccessRevocationConsumer();

            config.AddEntityFrameworkOutbox<PhotoDropDbContext>(outbox =>
            {
                outbox.UsePostgres();
                outbox.UseBusOutbox();
            });

            config.AddConfigureEndpointsCallback((context, name, endpoint) =>
            {
                if (!AccessRevocation.IsAccessRevocationEndpoint(name))
                {
                    endpoint.UseEntityFrameworkOutbox<PhotoDropDbContext>(context);
                }
            });

            if (string.IsNullOrWhiteSpace(rabbitMq.Host))
            {
                config.UsingInMemory((context, bus) =>
                {
                    context.GetRequiredService<ILoggerFactory>().CreateLogger("PhotoDrop.Messaging")
                        .LogWarning("RabbitMqConfiguration.Host is empty: in-memory bus, owner notifications do not reach Notification");
                    bus.ConfigureAccessRevocationEndpoint(context, accessEndpoint);
                    bus.ConfigureEndpoints(context);
                });
                return;
            }

            config.UsingRabbitMq((context, bus) =>
            {
                bus.Host(rabbitMq.Host);
                bus.ConfigureAccessRevocationEndpoint(context, accessEndpoint);
                bus.ConfigureEndpoints(context);
            });
        });

        return services;
    }
}
