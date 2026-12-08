using Identity.Application.Mapping;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Identity.Core.Exceptions;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.RefreshSession;

/// <summary>Renews the session from the refresh-token cookie (<c>POST /Identity/Refresh</c>, docs/archive/CLEANUP-AND-SESSION.md § 4.2).</summary>
public sealed record RefreshSession : IQuery<IdentityDto>;

public sealed class RefreshSessionHandler(
    SessionService sessionService,
    IUserIdentityRepository userIdentityRepository,
    TimeProvider timeProvider,
    IOptions<AdministrationConfiguration> options) : IQueryHandler<RefreshSession, IdentityDto>
{
    /// <exception cref="SessionExpiredException">No usable refresh token: sign in again.</exception>
    /// <exception cref="AccountBlockedException">The account is blocked.</exception>
    public async Task<IdentityDto> HandleAsync(RefreshSession query, CancellationToken cancellationToken)
    {
        var user = await sessionService.RenewAsync(cancellationToken) ?? throw new SessionExpiredException();
        await userIdentityRepository.TouchLastSeenAsync(user.Id, timeProvider.GetUtcNow().UtcDateTime,
            options.Value.LastSeenResolution, cancellationToken);
        return user.ToDto();
    }
}
