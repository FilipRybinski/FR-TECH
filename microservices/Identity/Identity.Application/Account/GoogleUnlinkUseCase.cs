using Identity.Application.Security;
using Identity.Core.Exceptions;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>
/// "Odłącz" Google (D-U6): needs a fresh confirmation ("Potwierdź, że to Ty"), and the account must have a password, so it
/// cannot lock itself out.
/// </summary>
public sealed record UnlinkGoogle(Guid UserId) : ICommand;

public sealed class UnlinkGoogleHandler(AccountActions actions, ReauthProofs proofs) : ICommandHandler<UnlinkGoogle>
{
    public async Task HandleAsync(UnlinkGoogle command, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(command.UserId, cancellationToken);
        if (user.GoogleSubject is null)
        {
            throw new GoogleNotLinkedException();
        }

        if (!user.HasPassword)
        {
            throw new PasswordRequiredException();
        }

        await proofs.RequireAsync(user, cancellationToken);
        user.UnlinkGoogle(actions.Now);
        // The session token says "googleLinked"; the stamp makes the frontend fetch the new state.
        await actions.PublishAccessChangedAsync(user, reissueCurrent: false, cancellationToken);
        await actions.SaveAndReissueCurrentAsync(user, cancellationToken);
    }
}
