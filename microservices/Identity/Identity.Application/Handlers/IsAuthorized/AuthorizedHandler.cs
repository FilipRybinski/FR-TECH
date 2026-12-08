using Identity.Application.Mapping;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;

namespace Identity.Application.Handlers.IsAuthorized;

/// <summary>
/// The session at application start (and whenever the frontend refreshes it):
/// <list type="bullet">
/// <item>no valid JWT → renewed from the refresh token when there is one (<see cref="SessionService.RenewAsync"/>), else null (guest);</item>
/// <item>account deleted → session ended, null;</item>
/// <item>account blocked → session ended, 403 <c>ACCOUNT_BLOCKED</c>;</item>
/// <item>role, modules or block changed since the token was issued → a new token, so the change applies without signing in again.</item>
/// </list>
/// </summary>
public sealed class AuthorizedHandler(
    IUserIdentityRepository userIdentityRepository,
    IHttpContextTokenService httpContextTokenService,
    SessionService sessionService,
    IUserSessionRepository sessions,
    TimeProvider timeProvider,
    IOptions<AdministrationConfiguration> options)
    : IAuthorizedHandler
{
    public async Task<IdentityDto?> HandleAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var session = await httpContextTokenService.ReadSessionAsync();
        Core.Entities._Identity? user;
        if (session is null)
        {
            // The JWT expired (or the browser dropped it on restart): a refresh token keeps the user signed in.
            // Guests without one are answered without a database query.
            user = await sessionService.RenewAsync(cancellationToken);
            if (user is null)
            {
                return null;
            }
        }
        else
        {
            user = await userIdentityRepository.GetSessionUserAsync(session.UserId, cancellationToken);
            if (user is null || user.IsDeactivated)
            {
                await sessionService.EndAsync(cancellationToken);
                return null;
            }

            if (user.IsBlockedAt(now))
            {
                await sessionService.EndAsync(cancellationToken);
                throw new AccountBlockedException(user.BlockedUntil, user.ShowBlockReason ? user.BlockReason : null);
            }

            if (!Guid.TryParse(session.AccessStamp, out var stamp) || stamp != user.AccessStamp)
            {
                // Signing out a device renews the stamp (D-U7), so its token lands here: a revoked session ends,
                // the others get a token with the new stamp.
                if (session.SessionId is { } sid && !await sessions.IsActiveAsync(sid, now, cancellationToken))
                {
                    await sessionService.EndAsync(cancellationToken);
                    return null;
                }

                sessionService.IssueAccessToken(user, session.SessionId);
            }

            if (session.SessionId is { } current)
            {
                await sessions.TouchAsync(current, now, SessionService.LastSeenResolution, cancellationToken);
            }
        }

        await userIdentityRepository.TouchLastSeenAsync(user.Id, now, options.Value.LastSeenResolution, cancellationToken);
        return user.ToDto();
    }
}
