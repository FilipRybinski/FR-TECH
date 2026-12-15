using Identity.Application.Messages;
using Identity.Application.Services;
using Identity.Core.Entities;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Commands.ResendConfirmationEmail;

public sealed class ResendConfirmationEmailHandler(
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork) : ICommandHandler<ResendConfirmationEmail>
{
    public async Task HandleAsync(ResendConfirmationEmail command, CancellationToken cancellationToken)
    {
        // The same work for every address (unknown, already confirmed or not): the account is looked up in the background,
        // which sends nothing for an unknown or confirmed one, so neither the answer nor its time tells the cases apart.
        await publisher.PublishAsync(
            new SendAccountEmail(Guid.CreateVersion7(), Guid.Empty, AccountEmailKind.Confirmation, _Identity.NormalizeEmail(command.Email)),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
