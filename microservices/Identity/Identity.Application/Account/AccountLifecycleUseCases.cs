using ActionTokens.Contracts;
using Identity.Application.Security;
using Identity.Application.Services;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Entities;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>Body of <c>DeactivateAccount</c>; the password only for accounts that have one (D-U8).</summary>
public sealed record DeactivateAccountRequest(string? Password);

/// <param name="Confirmation"><c>USUŃ</c> or <c>DELETE</c>, any case.</param>
public sealed record DeleteAccountRequest(string? Password, string Confirmation);

public sealed record TokenRequest(string Token);

public sealed record ReactivateAccountRequest(string Reactivation);

/// <summary>True when done now (204), false when a confirmation link was sent instead (202, account without a password).</summary>
public sealed record DeactivateAccount(Guid UserId, string? Password) : IQuery<bool>;

/// <summary>Null when a confirmation link was sent instead (202).</summary>
public sealed record DeleteAccount(Guid UserId, string? Password, string Confirmation) : IQuery<AccountActionDto?>;

public sealed record ConfirmAccountAction(string Token) : IQuery<AccountActionDto>;

/// <summary>"Aktywuj konto" / "Przywróć konto" after signing in (ticket from the sign-in answer).</summary>
public sealed record ReactivateAccount(string Reactivation) : IQuery<IdentityDto>;

/// <summary>Turning the account off and deleting it, shared by the direct and the e-mailed confirmation.</summary>
public sealed class AccountLifecycle(
    AccountActions actions,
    IAdminUserRepository admins,
    SessionService sessionService,
    ITwoFactorDisableRepository disableRequests,
    IOptions<AdministrationConfiguration> administration)
{
    public DateTime DeletionAt(_Identity user) => (user.DeletedAt ?? actions.Now) + administration.Value.DeletedAccountRetention;

    /// <summary>The last active administrator cannot leave: nobody could run the panel (same rule as the admin panel).</summary>
    public async Task EnsureNotLastAdministratorAsync(_Identity user, CancellationToken cancellationToken)
    {
        var now = actions.Now;
        if (user.IsActiveAdministratorAt(now) && await admins.CountActiveAdministratorsAsync(user.Id, now, cancellationToken) == 0)
        {
            throw new LastAdministratorException();
        }
    }

    public async Task DeactivateAsync(_Identity user, bool fromThisBrowser, CancellationToken cancellationToken)
    {
        user.Deactivate(actions.Now);
        await CancelDisableAsync(user, cancellationToken);
        await actions.NoticeAsync(user, AccountNoticeKind.AccountDeactivated, cancellationToken);
        await EndAsync(user, fromThisBrowser, cancellationToken);
    }

    public async Task<AccountActionDto> DeleteAsync(_Identity user, bool fromThisBrowser, CancellationToken cancellationToken)
    {
        user.DeleteBySelf(actions.Now);
        await CancelDisableAsync(user, cancellationToken);
        var deletionAt = DeletionAt(user);
        await actions.NoticeAsync(user, AccountNoticeKind.AccountDeletionScheduled, cancellationToken, date: deletionAt);
        await EndAsync(user, fromThisBrowser, cancellationToken);
        return new AccountActionDto("delete", deletionAt);
    }

    /// <summary>D1 (W2): deactivating or deleting the account cancels a waiting request to switch two-step verification off.</summary>
    private Task CancelDisableAsync(_Identity user, CancellationToken cancellationToken) =>
        disableRequests.CancelPendingAsync(user.Id, TwoFactorDisableRequest.Reasons.AccountChanged, actions.Now, cancellationToken);

    private async Task EndAsync(_Identity user, bool fromThisBrowser, CancellationToken cancellationToken)
    {
        await actions.PublishAccessChangedAsync(user, reissueCurrent: false, cancellationToken);
        await actions.PublishSuspendedAsync(user, suspended: true, cancellationToken);
        await actions.SaveAndEndSessionsAsync(user, keepCurrent: false, cancellationToken);
        if (fromThisBrowser)
        {
            await sessionService.EndAsync(cancellationToken);
        }
    }
}

public sealed class DeactivateAccountHandler(AccountActions actions, AccountLifecycle lifecycle) : IQueryHandler<DeactivateAccount, bool>
{
    public async Task<bool> HandleAsync(DeactivateAccount query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        await lifecycle.EnsureNotLastAdministratorAsync(user, cancellationToken);
        if (!user.HasPassword)
        {
            await actions.SendLinkAsync(user, Messages.AccountEmailKind.AccountDeactivation, cancellationToken);
            await actions.SaveAsync(cancellationToken);
            return false;
        }

        await actions.EnsurePasswordAsync(user, query.Password, cancellationToken);
        await lifecycle.DeactivateAsync(user, fromThisBrowser: true, cancellationToken);
        return true;
    }
}

public sealed class DeleteAccountHandler(AccountActions actions, AccountLifecycle lifecycle) : IQueryHandler<DeleteAccount, AccountActionDto?>
{
    public async Task<AccountActionDto?> HandleAsync(DeleteAccount query, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(query.UserId, cancellationToken);
        await lifecycle.EnsureNotLastAdministratorAsync(user, cancellationToken);
        if (!user.HasPassword)
        {
            await actions.SendLinkAsync(user, Messages.AccountEmailKind.AccountDeletion, cancellationToken);
            await actions.SaveAsync(cancellationToken);
            return null;
        }

        await actions.EnsurePasswordAsync(user, query.Password, cancellationToken);
        return await lifecycle.DeleteAsync(user, fromThisBrowser: true, cancellationToken);
    }
}

public sealed class ConfirmAccountActionHandler(
    IActionTokensClient actionTokens,
    IAccountRepository accounts,
    AccountLifecycle lifecycle,
    IUnitOfWork unitOfWork) : IQueryHandler<ConfirmAccountAction, AccountActionDto>
{
    public async Task<AccountActionDto> HandleAsync(ConfirmAccountAction query, CancellationToken cancellationToken)
    {
        // One page for both links: the token itself says which action it allows.
        var purpose = ActionTokenPurpose.AccountDeletion;
        var userId = await actionTokens.CheckAsync(purpose, query.Token, cancellationToken);
        if (userId is null)
        {
            purpose = ActionTokenPurpose.AccountDeactivation;
            userId = await actionTokens.CheckAsync(purpose, query.Token, cancellationToken)
                     ?? throw new InvalidAccountLinkException();
        }

        AccountActionDto result = new("deactivate");
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var user = await accounts.GetForUpdateAsync(userId.Value, ct) ?? throw new InvalidAccountLinkException();
            await lifecycle.EnsureNotLastAdministratorAsync(user, ct);
            if (purpose == ActionTokenPurpose.AccountDeletion)
            {
                result = await lifecycle.DeleteAsync(user, fromThisBrowser: false, ct);
            }
            else if (!user.IsDeactivated)
            {
                await lifecycle.DeactivateAsync(user, fromThisBrowser: false, ct);
            }

            await actionTokens.ConsumeCheckedAsync(purpose, query.Token, userId.Value, ct);
        }, cancellationToken);

        return result;
    }
}

public sealed class ReactivateAccountHandler(
    ISignInTickets tickets,
    IAccountRepository accounts,
    AccountActions actions,
    SignInFlow flow) : IQueryHandler<ReactivateAccount, IdentityDto>
{
    public async Task<IdentityDto> HandleAsync(ReactivateAccount query, CancellationToken cancellationToken)
    {
        if (tickets.Read(SignInTicketPurpose.Reactivation, query.Reactivation) is not { } ticket
            || await accounts.GetForUpdateAsync(ticket.UserId, cancellationToken, includeDeletedBySelf: true) is not { } user
            || user.IsBlockedAt(actions.Now)
            // The account changed since the sign-in that issued the ticket (address, password, role, a device signed out).
            || user.AccessStamp != ticket.AccessStamp
            // Two-step verification was switched on (that does not renew the stamp) after the ticket: sign in again, with the second step.
            || user.TwoFactorEnabledAt != ticket.TwoFactorEnabledAt)
        {
            throw new ReactivationExpiredException();
        }

        if (user.IsDeactivated || user.IsDeletedBySelf)
        {
            user.Reactivate(actions.Now);
            await actions.PublishAccessChangedAsync(user, reissueCurrent: false, cancellationToken);
            await actions.PublishSuspendedAsync(user, suspended: false, cancellationToken);
            await actions.SaveAsync(cancellationToken);
        }

        var method = SignInFlow.Method(ticket.Method);
        return await flow.StartAsync(user, ticket.RememberMe, method, TwoFactorDecision.On(ticket.TwoFactorEnabledAt),
            secondStepVerified: false, cancellationToken);
    }
}
