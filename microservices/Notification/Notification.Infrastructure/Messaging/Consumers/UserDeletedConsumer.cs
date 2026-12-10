using UserDeleted = global::Identity.Contracts.UserDeleted;
using MassTransit;
using Microsoft.Extensions.Logging;
using Notification.Application.Commands;
using Shared.Core.Abstractions;

namespace Notification.Infrastructure.Messaging.Consumers;

/// <summary>Identity removed an account for good: its personal notifications and states go too. Idempotent.</summary>
internal sealed class UserDeletedConsumer(ICommandHandler<DeleteUserData> handler, ILogger<UserDeletedConsumer> logger)
    : IConsumer<UserDeleted>
{
    public async Task Consume(ConsumeContext<UserDeleted> context)
    {
        await handler.HandleAsync(new DeleteUserData(context.Message.UserId), context.CancellationToken);
        logger.LogInformation("Notifications of removed user {UserId} deleted", context.Message.UserId);
    }
}
