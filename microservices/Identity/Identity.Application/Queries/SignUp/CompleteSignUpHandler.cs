using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignUp;

public sealed class CompleteSignUpHandler(
    MailboxSignUp signUp,
    IPasswordManager passwords,
    IRequestClient client,
    IOptions<SignInCodeConfiguration> features,
    IOptions<TermsConfiguration> terms) : ICommandHandler<CompleteSignUp>
{
    public async Task HandleAsync(CompleteSignUp command, CancellationToken cancellationToken)
    {
        if (!features.Value.SignUpLinkEnabled) throw new InvalidAccountLinkException();
        if (command.TermsVersion != terms.Value.CurrentVersion) throw new TermsChangedException();
        if (!SignUpTicketSecrets.IsLinkToken(command.Token)) throw new InvalidAccountLinkException();

        await signUp.ActivateAsync(new MailboxSignUpRequest(SignUpMethod.Link, null, Guid.Empty,
            SignUpTicketSecrets.LinkHash(command.Token), passwords.Secure(command.Password), SignUpNetwork.Key(client.IpAddress),
            command.Language), cancellationToken);
    }
}
