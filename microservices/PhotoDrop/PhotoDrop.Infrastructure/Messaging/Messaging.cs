using Grpc.Core;
using InternalClient.Grpc;
using InternalClient.Grpc.Identity;
using Mailer.Contracts;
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
    public Task NotifyAsync(Guid ownerUserId, OwnerMessage message, string? link, CancellationToken cancellationToken) =>
        publishEndpoint.Publish(new SendUserNotification(Guid.CreateVersion7(), ownerUserId, message.Title, message.Text, link,
            MessageKey: message.Key, MessageParameters: message.Parameters), cancellationToken);
}

/// <summary>
/// The reminder before the end of a collection goes to Mailer through the EF outbox: written with the job's SaveChanges, in the same
/// transaction as <c>EndReminderSentAt</c>. Identity is asked here only whether the owner still has a verified address (otherwise the
/// reminder is switched off); the message carries the owner's id, never the address: Mailer reads the current address and language
/// from Identity right before it sends.
/// </summary>
internal sealed class EndReminderSender(IdentityRpc.IdentityRpcClient identity, InternalCallOptions callOptions, IPublishEndpoint publishEndpoint)
    : IEndReminderSender
{
    public async Task<bool> QueueAsync(EndReminderMail mail, CancellationToken cancellationToken)
    {
        UserReply owner;
        try
        {
            owner = await callOptions.InvokeAsync(() => identity.GetUserAsync(new UserRequest { Id = mail.OwnerUserId.ToString() },
                callOptions.CreateHeaders(), callOptions.Deadline, cancellationToken).ResponseAsync);
        }
        catch (RpcException exception) when (exception.StatusCode == StatusCode.NotFound)
        {
            return false;
        }

        // Only a confirmed address: this e-mail is sent on our initiative, not as an answer to the user's action.
        if (!owner.EmailConfirmed || string.IsNullOrWhiteSpace(owner.Email))
        {
            return false;
        }

        // The id is the one of the reminder (the event): a redelivery or a second attempt carries the same Message-ID.
        await publishEndpoint.Publish(new CollectionEndReminderEmail(mail.EventId, mail.OwnerUserId, mail.CollectionName,
            DateTime.SpecifyKind(mail.ClosesAtUtc, DateTimeKind.Utc), mail.PanelUrl), cancellationToken);
        return true;
    }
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
        services.AddScoped<IEndReminderSender, EndReminderSender>();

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
