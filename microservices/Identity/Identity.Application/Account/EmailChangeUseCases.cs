using ActionTokens.Contracts;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>Body of <c>POST /Identity/RequestEmailChange</c> (D-U3).</summary>
public sealed record RequestEmailChangeRequest(string NewEmail);

public sealed record RequestEmailChange(Guid UserId, string NewEmail) : ICommand;

/// <summary>Sends the confirmation link to the pending address again (cooldown 1 per minute).</summary>
public sealed record ResendEmailChange(Guid UserId) : ICommand;

public sealed record CancelEmailChange(Guid UserId) : ICommand;

/// <summary>Link from the new mailbox, without signing in.</summary>
public sealed record ConfirmEmailChange(string Token) : IQuery<EmailChangedDto>;

/// <summary>
/// New address + a fresh confirmation ("Potwierdź, że to Ty") → link to the new address (24 h), notice to the old one. The account keeps the old
/// address until the link is used.
/// </summary>
public sealed class RequestEmailChangeHandler(AccountActions actions, IAccountRepository accounts, ReauthProofs proofs) : ICommandHandler<RequestEmailChange>
{
    public async Task HandleAsync(RequestEmailChange command, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(command.UserId, cancellationToken);
        var newEmail = _Identity.NormalizeEmail(command.NewEmail);
        if (newEmail == user.Email)
        {
            throw new EmailUnchangedException();
        }

        await proofs.RequireAsync(user, cancellationToken);
        // Checked after the confirmation, so the form cannot be used to probe addresses (HANDOFF "Otwarte", EMAIL_TAKEN).
        if (await accounts.IsEmailTakenAsync(newEmail, user.Id, cancellationToken))
        {
            throw new EmailTakenByAnotherException();
        }

        user.RequestEmailChange(newEmail, actions.Now);
        await actions.SendLinkAsync(user, Messages.AccountEmailKind.EmailChange, cancellationToken);
        await actions.NoticeAsync(user, AccountNoticeKind.EmailChangeRequested, cancellationToken, detail: newEmail);
        await actions.SaveAsync(cancellationToken);
    }
}

public sealed class ResendEmailChangeHandler(AccountActions actions) : ICommandHandler<ResendEmailChange>
{
    public async Task HandleAsync(ResendEmailChange command, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(command.UserId, cancellationToken);
        if (user.PendingEmail is null)
        {
            throw new NoPendingEmailChangeException();
        }

        await actions.SendLinkAsync(user, Messages.AccountEmailKind.EmailChange, cancellationToken);
        await actions.SaveAsync(cancellationToken);
    }
}

public sealed class CancelEmailChangeHandler(AccountActions actions, IActionTokensClient actionTokens) : ICommandHandler<CancelEmailChange>
{
    public async Task HandleAsync(CancelEmailChange command, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(command.UserId, cancellationToken);
        if (user.PendingEmail is null)
        {
            throw new NoPendingEmailChangeException();
        }

        user.CancelEmailChange();
        await actions.SaveAsync(cancellationToken);
        // The link would find no pending address anyway; revoking it is clean-up.
        await actionTokens.RevokeAsync(ActionTokenPurpose.EmailChange, user.Id, cancellationToken);
    }
}

/// <summary>
/// The new address becomes the e-mail, every device is signed out, the old address gets "Adres e-mail zmieniony".
/// The Google connection stays (it goes by Google's id, not the address).
/// </summary>
public sealed class ConfirmEmailChangeHandler(
    IActionTokensClient actionTokens,
    IAccountRepository accounts,
    AccountActions actions,
    IEmailSignInCodeRepository signInCodes,
    IUnitOfWork unitOfWork,
    ITwoFactorDisableRepository? disableRequests = null) : IQueryHandler<ConfirmEmailChange, EmailChangedDto>
{
    public async Task<EmailChangedDto> HandleAsync(ConfirmEmailChange query, CancellationToken cancellationToken)
    {
        const ActionTokenPurpose purpose = ActionTokenPurpose.EmailChange;
        var userId = await actionTokens.CheckAsync(purpose, query.Token, cancellationToken)
                     ?? throw new InvalidAccountLinkException();

        string email = string.Empty;
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var user = await accounts.GetForUpdateAsync(userId, ct) ?? throw new InvalidAccountLinkException();
            if (user.PendingEmail is not { } pending)
            {
                throw new InvalidAccountLinkException();
            }

            if (await accounts.IsEmailTakenAsync(pending, user.Id, ct))
            {
                throw new EmailTakenByAnotherException();
            }

            var oldEmail = user.Email;
            user.ConfirmEmailChange(actions.Now);
            // D1 (W2): a changed address cancels a waiting request to switch two-step verification off.
            await CancelDisableAsync(user.Id, actions.Now, ct);
            email = user.Email;
            await actions.NoticeAsync(user, AccountNoticeKind.EmailChanged, ct, to: oldEmail, detail: email);
            await actions.PublishAccessChangedAsync(user, reissueCurrent: false, ct);
            // The unique index on Email is the last guard against a race with a sign-up.
            await actions.SaveAndEndSessionsAsync(user, keepCurrent: false, ct);
            // A sign-in code made for the old address must not work any more. The new access stamp already kills it (every
            // statement on a code checks the stamp); the row is deleted as well so no trace of it is left.
            await signInCodes.DeleteForUserAsync(user.Id, ct);
            await actionTokens.ConsumeCheckedAsync(purpose, query.Token, userId, ct);
        }, cancellationToken);

        return new EmailChangedDto(email);
    }

    private Task CancelDisableAsync(Guid userId, DateTime now, CancellationToken cancellationToken) =>
        disableRequests?.CancelPendingAsync(userId, Identity.Core.Entities.TwoFactorDisableRequest.Reasons.AccountChanged, now, cancellationToken)
        ?? Task.CompletedTask;
}
