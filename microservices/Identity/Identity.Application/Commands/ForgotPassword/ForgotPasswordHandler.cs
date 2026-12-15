using Identity.Application.Messages;
using Identity.Application.Services;
using Identity.Core.Entities;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Commands.ForgotPassword;

public sealed class ForgotPasswordHandler(
    IMessagePublisher publisher,
    IUnitOfWork unitOfWork) : ICommandHandler<ForgotPassword>
{
    public async Task HandleAsync(ForgotPassword command, CancellationToken cancellationToken)
    {
        // The same work for every address, known or not: no account is looked up here, so neither the answer nor its time
        // reveals who has one. Whether the address has an account is decided in the background, with the cooldown.
        await publisher.PublishAsync(
            new SendAccountEmail(Guid.CreateVersion7(), Guid.Empty, AccountEmailKind.PasswordReset, _Identity.NormalizeEmail(command.Email)),
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
