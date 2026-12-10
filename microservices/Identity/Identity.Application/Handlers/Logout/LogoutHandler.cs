using Identity.Application.Security;

namespace Identity.Application.Handlers.Logout;

/// <summary>Signs out on this device; works with an expired JWT too, because the refresh token is what gets revoked.</summary>
public sealed class LogoutHandler(SessionService sessionService) : ILogoutHandler
{
    public async Task<bool> HandleAsync(CancellationToken cancellationToken)
    {
        await sessionService.EndAsync(cancellationToken);
        return true;
    }
}
