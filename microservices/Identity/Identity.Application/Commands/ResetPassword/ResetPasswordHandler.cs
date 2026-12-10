using ActionTokens.Contracts;
using Identity.Application.Account;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Logging;
using Shared.Core.Abstractions;

namespace Identity.Application.Commands.ResetPassword;

/// <summary>
/// A new password from the reset (or "Ustaw hasło", D-U1) link. Every device is signed out at once (D-U4): sessions are
/// revoked and the stamp change makes the session tokens stale in every service.
/// </summary>
public sealed class ResetPasswordHandler(
    IActionTokensClient actionTokens,
    IAccountRepository accounts,
    AccountActions actions,
    IPasswordManager passwordManager,
    IUnitOfWork unitOfWork,
    ILogger<ResetPasswordHandler> logger) : ICommandHandler<ResetPassword>
{
    public async Task HandleAsync(ResetPassword command, CancellationToken cancellationToken)
    {
        const ActionTokenPurpose purpose = ActionTokenPurpose.PasswordReset;
        var userId = await actionTokens.CheckAsync(purpose, command.Token, cancellationToken)
                     ?? throw new InvalidAccountLinkException();

        // Hash outside the transaction: it is slow on purpose and must not hold the row lock.
        var securedPassword = passwordManager.Secure(command.Password);

        // Change first, consume last, in one transaction: two requests with the same link both pass the check,
        // but the second one's consume fails, rolling its change back.
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var user = await accounts.GetForUpdateAsync(userId, ct) ?? throw new InvalidAccountLinkException();
            var now = actions.Now;
            user.SetPassword(securedPassword, now);
            // The link reached the mailbox, so it also confirms the address.
            user.ConfirmEmail(now);

            // A new password ends every session: whoever knew the old one is signed out everywhere.
            await actions.EndSessionsAsync(user, keepCurrent: false, ct);
            await actions.NoticeAsync(user, AccountNoticeKind.PasswordChanged, ct);
            await actions.PublishAccessChangedAsync(user, reissueCurrent: false, ct);
            await unitOfWork.SaveChangesAsync(ct);

            await actionTokens.ConsumeCheckedAsync(purpose, command.Token, userId, ct);
        }, cancellationToken);

        // Clean-up only: the reset confirmed the address, so a pending confirmation link changes nothing any more.
        // The password is already changed, so a failure here must not fail the request.
        try
        {
            await actionTokens.RevokeAsync(ActionTokenPurpose.EmailConfirmation, userId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Confirmation links of user {UserId} were not revoked after a password reset", userId);
        }
    }
}
