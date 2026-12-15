using Identity.Core.Exceptions;
using Shared.Core.Abstractions;

namespace Identity.Application.Account;

/// <summary>"Odłącz" Google (D-U6): needs the password, so an account without one cannot lock itself out.</summary>
public sealed record UnlinkGoogle(Guid UserId, string Password) : ICommand;

public sealed class UnlinkGoogleHandler(AccountActions actions) : ICommandHandler<UnlinkGoogle>
{
    public async Task HandleAsync(UnlinkGoogle command, CancellationToken cancellationToken)
    {
        var user = await actions.LoadAsync(command.UserId, cancellationToken);
        if (user.GoogleSubject is null)
        {
            throw new GoogleNotLinkedException();
        }

        await actions.EnsurePasswordAsync(user, command.Password, cancellationToken);
        user.UnlinkGoogle(actions.Now);
        // The session token says "googleLinked"; the stamp makes the frontend fetch the new state.
        await actions.PublishAccessChangedAsync(user, reissueCurrent: false, cancellationToken);
        await actions.SaveAndReissueCurrentAsync(user, cancellationToken);
    }
}
