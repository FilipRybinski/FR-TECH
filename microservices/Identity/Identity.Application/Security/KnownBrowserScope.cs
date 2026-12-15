using Identity.Core.Entities;
using Identity.Core.Repositories;

namespace Identity.Application.Security;

/// <summary>
/// Resolves the current browser for sign-in limits and remembers a browser after a fully verified password reset.
/// </summary>
public sealed class KnownBrowserScope(IHttpContextTokenService cookies, IKnownBrowserRepository browsers, TimeProvider timeProvider)
{
    internal async Task<(Guid UserId, string Hash)?> FindAsync(string normalizedEmail, CancellationToken cancellationToken)
    {
        if (BrowserId.Validate(cookies.ReadBrowserId()) is not { } browserId)
        {
            return null;
        }

        var hash = BrowserId.Hash(browserId);
        var validSince = timeProvider.GetUtcNow().UtcDateTime - KnownBrowser.Lifetime;
        var userId = await browsers.FindUserIdAsync(normalizedEmail, hash, validSince, cancellationToken);
        return userId is { } id ? (id, hash) : null;
    }

    internal async Task<string> RememberAfterResetAsync(Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        // The reset revoked the old browsers. Issue a new identifier instead of trusting a pre-reset cookie again.
        var browserId = BrowserId.Create();
        await browsers.RememberAsync(userId, BrowserId.Hash(browserId), now, cancellationToken);
        return browserId;
    }

    internal void SetCookie(string browserId, DateTime now) => cookies.SetBrowserId(browserId, now + KnownBrowser.Lifetime);
}
