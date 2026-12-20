using ActionTokens.Contracts;
using Identity.Application.Services;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Shared.Core.Abstractions;

namespace Identity.Application.Commands.ResetPassword;

/// <summary>
/// Asks whether a password reset link still works, so the page can show "Link wygasł" before the user types a new password.
/// Read only: the link is not consumed, nothing is changed and no counter moves (a mail scanner or a preview may open the page).
/// </summary>
public sealed record ValidateResetPassword(string Token) : IQuery<ResetPasswordCheckDto>;

/// <summary>What the reset page may know before the first send: whether a code from the second step will be asked for.</summary>
public sealed record ResetPasswordCheckDto(bool TwoFactorRequired);

/// <summary>
/// The same checks as <see cref="ResetPasswordHandler"/> before it changes anything: the link exists for this purpose, carries a
/// stamp, and the account is live, confirmed and still on that stamp. Every failure is the same <see cref="InvalidAccountLinkException"/>,
/// so an unknown, used or expired link and a link of a missing or changed account cannot be told apart.
/// </summary>
public sealed class ValidateResetPasswordHandler(IActionTokensClient actionTokens, IAccountRepository accounts)
    : IQueryHandler<ValidateResetPassword, ResetPasswordCheckDto>
{
    public async Task<ResetPasswordCheckDto> HandleAsync(ValidateResetPassword query, CancellationToken cancellationToken)
    {
        var checkedToken = await actionTokens.CheckStampedAsync(ActionTokenPurpose.PasswordReset, query.Token, cancellationToken);
        if (checkedToken is not { SubjectStamp: { } stamp })
        {
            throw new InvalidAccountLinkException();
        }

        var user = await accounts.GetUntrackedAsync(checkedToken.SubjectId, cancellationToken);
        if (user is not { IsEmailConfirmed: true } || user.AccessStamp != stamp)
        {
            throw new InvalidAccountLinkException();
        }

        var account = await accounts.GetAccountByStampAsync(user.Id, stamp, cancellationToken) ?? throw new InvalidAccountLinkException();

        // The link is the proof here: the first send of the form would say the same ("a code is needed") without counting anything.
        return new ResetPasswordCheckDto(account.TwoFactorEnabled);
    }
}
