using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignUp;

public sealed record IssueSignUpLink(Guid RequestId) : IQuery<SignUpLinkDelivery?>;

/// <summary>The private delivery response, used only in memory by Identity and Mailer.</summary>
public sealed class SignUpLinkDelivery(string url, string email, string language)
{
    public string Url { get; } = url;
    public string Email { get; } = email;
    public string Language { get; } = language;
}

public sealed class IssueSignUpLinkHandler(
    SignUpTicketSecrets secrets,
    IAccountRepository accounts,
    IUnitOfWork unitOfWork,
    IOptions<AccountLinksConfiguration> links,
    IOptions<SignInCodeConfiguration> features,
    TimeProvider timeProvider) : IQueryHandler<IssueSignUpLink, SignUpLinkDelivery?>
{
    public async Task<SignUpLinkDelivery?> HandleAsync(IssueSignUpLink query, CancellationToken cancellationToken)
    {
        if (!features.Value.SignUpLinkEnabled) return null;

        SignUpLinkDelivery? result = null;
        await unitOfWork.TryExecuteInTransactionAsync(async ct =>
        {
            // Lock in activation order: the generation first, then the account. If the account became ineligible,
            // return no URL and roll back the attempt to replace the secret.
            var issued = await secrets.IssueLinkAsync(query.RequestId, ct);
            if (issued is null || !SignUpEmails.CanClaim(await accounts.GetForClaimAsync(issued.Email, ct), timeProvider.GetUtcNow().UtcDateTime))
            {
                return false;
            }

            result = new SignUpLinkDelivery($"{links.Value.CompleteSignUpUrl}#token={issued.Token}", issued.Email, issued.Language);
            return true;
        }, cancellationToken);
        return result;
    }
}
