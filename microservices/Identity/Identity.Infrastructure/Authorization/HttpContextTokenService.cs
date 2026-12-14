using System.Security.Claims;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Core.DTO;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Shared.Core.Access;
using Shared.Core.Configuration;
using Shared.Core.Policies;

namespace Identity.Infrastructure.Authorization;

internal sealed class HttpContextTokenService(
    IHttpContextAccessor httpContextAccessor,
    IOptions<CookieSettingsConfiguration> cookieSettings,
    IOptions<RefreshTokenConfiguration> refreshSettings)
    : IHttpContextTokenService
{
    private const string CookieName = "token";
    private const string BrowserCookieName = "browser_id";
    private readonly CookieSettingsConfiguration _cookieSettings = cookieSettings.Value;
    private readonly RefreshTokenConfiguration _refreshSettings = refreshSettings.Value;

    private HttpContext HttpContext =>
        httpContextAccessor.HttpContext ?? throw new InvalidOperationException("No active HTTP request.");

    public async Task<Guid?> AuthenticateAsync()
    {
        // Endpoints without [Authorize] are not authenticated by the middleware (no default scheme),
        // so the session cookie is validated here explicitly.
        var result = await HttpContext.AuthenticateAsync(AuthPolicies.External);
        if (!result.Succeeded)
        {
            return null;
        }

        return Guid.TryParse(result.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var identifier)
            ? identifier
            : null;
    }

    public async Task<SessionToken?> ReadSessionAsync()
    {
        var result = await HttpContext.AuthenticateAsync(AuthPolicies.ExternalSession);
        if (!result.Succeeded)
        {
            return null;
        }

        return Guid.TryParse(result.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var identifier)
            ? new SessionToken(identifier, result.Principal.FindFirstValue(AccessClaims.AccessStamp),
                Guid.TryParse(result.Principal.FindFirstValue(SessionClaims.SessionId), out var sid) ? sid : null)
            : null;
    }

    public void Set(JwtDto jwt) =>
        HttpContext.Response.Cookies.Append(CookieName, jwt.AccessToken, CreateCookieOptions(_cookieSettings.Path, null));

    public string? ReadRefreshToken() =>
        HttpContext.Request.Cookies.TryGetValue(_refreshSettings.CookieName, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;

    public void SetRefreshToken(string token, DateTime? expiresAt) =>
        HttpContext.Response.Cookies.Append(_refreshSettings.CookieName, token, CreateCookieOptions(_refreshSettings.CookiePath,
            expiresAt is { } end ? new DateTimeOffset(DateTime.SpecifyKind(end, DateTimeKind.Utc)) : null));

    public string? ReadBrowserId() =>
        HttpContext.Request.Cookies.TryGetValue(BrowserCookieName, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;

    public void SetBrowserId(string value, DateTime expiresAt) =>
        HttpContext.Response.Cookies.Append(BrowserCookieName, value, CreateCookieOptions("/Identity",
            new DateTimeOffset(DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc))));

    /// <summary>Removes the session cookies; <c>browser_id</c> stays, so a sign-out does not make the browser new.</summary>
    public void Remove()
    {
        var past = DateTimeOffset.UnixEpoch;
        HttpContext.Response.Cookies.Append(CookieName, string.Empty, CreateCookieOptions(_cookieSettings.Path, past));
        HttpContext.Response.Cookies.Append(_refreshSettings.CookieName, string.Empty,
            CreateCookieOptions(_refreshSettings.CookiePath, past));
    }

    /// <param name="expires">Null = a browser-session cookie (gone when the browser closes).</param>
    private CookieOptions CreateCookieOptions(string? path, DateTimeOffset? expires) => new()
    {
        Expires = expires,
        HttpOnly = true,
        Secure = true,
        IsEssential = true,
        SameSite = SameSiteMode.Lax,
        Path = path,
        Domain = _cookieSettings.Domain,
    };
}
