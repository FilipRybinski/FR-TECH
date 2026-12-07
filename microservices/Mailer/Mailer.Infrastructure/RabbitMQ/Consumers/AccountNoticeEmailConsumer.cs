using MassTransit;
using Mailer.Contracts;
using Mailer.Core.Abstractions;

namespace Mailer.Infrastructure.RabbitMQ.Consumers;

internal sealed class AccountNoticeEmailConsumer(IMailboxHandler<AccountNoticeEmail> handler) : IConsumer<AccountNoticeEmail>
{
    public Task Consume(ConsumeContext<AccountNoticeEmail> context) => handler.HandleAsync(context.Message, context.CancellationToken);
}
