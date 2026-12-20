using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Mailer.Contracts;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>Body of <c>POST /Identity/ChangePassword</c> (D-U4).</summary>
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record ChangePassword(Guid UserId, string CurrentPassword, string NewPassword) : ICommand;

/// <summary>"Wyślij link do ustawienia hasła" of an account created with Google (D-U1).</summary>
public sealed record SendSetPasswordLink(Guid UserId) : ICommand;

/// <summary>
/// Current + new password. The other devices are signed out (this one stays, with a new token), the user gets
/// "Hasło zostało zmienione".
/// </summary>
public sealed class ChangePasswordHandler(AccountActions actions, ITwoFactorDisableRepository? requests = null) : ICommandHandler<ChangePassword>
{
    public async Task HandleAsync(ChangePassword command, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(command.UserId, cancellationToken);
        await actions.EnsurePasswordAsync(user, command.CurrentPassword, cancellationToken);

        user.SetPassword(actions.Secure(command.NewPassword), actions.Now);
        await actions.NoticeAsync(user, requests, AccountNoticeKind.PasswordChanged, cancellationToken);
        await actions.PublishAccessChangedAsync(user, reissueCurrent: false, cancellationToken);
        await actions.SaveAndEndSessionsAsync(user, keepCurrent: true, cancellationToken);
        // After the commit: a session ended in parallel gets no token (SaveAndEndSessionsAsync refused it).
        await actions.IssueCurrentTokenAsync(user, cancellationToken);
    }
}

/// <summary>
/// The link opens the usual reset page with a reset token (60 min, single use); only the e-mail's text differs.
/// ActionTokens' cooldown (1 per minute) stops flooding the mailbox; the answer does not wait for it.
/// </summary>
public sealed class SendSetPasswordLinkHandler(AccountActions actions) : ICommandHandler<SendSetPasswordLink>
{
    public async Task HandleAsync(SendSetPasswordLink command, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(command.UserId, cancellationToken);
        if (user.HasPassword)
        {
            throw new PasswordAlreadySetException();
        }

        await actions.SendLinkAsync(user, Messages.AccountEmailKind.SetPassword, cancellationToken);
        await actions.SaveAsync(cancellationToken);
    }
}
