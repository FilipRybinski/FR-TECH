using Identity.Application.Services;
using Mailer.Contracts;
using MassTransit;

namespace Identity.Infrastructure.Messaging;

/// <summary>
/// The scoped <see cref="IPublishEndpoint"/> is the EF outbox (bus outbox in HTTP requests, consumer outbox in consumers),
/// so messages are written with the next SaveChanges and delivered after the commit.
/// </summary>
internal sealed class MessagePublisher(IPublishEndpoint publishEndpoint) : IMessagePublisher
{
    public Task PublishAsync<T>(T message, CancellationToken cancellationToken) where T : class =>
        message is AccountNoticeEmail { Kind: AccountNoticeKind.NewSignIn } alert
            ? publishEndpoint.Publish(message, context => context.MessageId = alert.Id, cancellationToken)
            : publishEndpoint.Publish(message, cancellationToken);
}
