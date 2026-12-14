using MassTransit;
using Mailer.Contracts;
using Mailer.Core.Abstractions;

namespace Mailer.Infrastructure.RabbitMQ.Consumers;

internal sealed class CollectionEndReminderEmailConsumer(IMailboxHandler<CollectionEndReminderEmail> handler) : IConsumer<CollectionEndReminderEmail>
{
    public Task Consume(ConsumeContext<CollectionEndReminderEmail> context) => handler.HandleAsync(context.Message, context.CancellationToken);
}
