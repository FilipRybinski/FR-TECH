using Mailer.Contracts;
using MassTransit;

namespace Mailer.Infrastructure.RabbitMQ.Consumers;

/// <summary>Acknowledges the retired message type so queued confirmation links are discarded at cutover.</summary>
internal sealed class ConfirmationEmailConsumer : IConsumer<ConfirmationEmail>
{
    public Task Consume(ConsumeContext<ConfirmationEmail> context) => Task.CompletedTask;
}
