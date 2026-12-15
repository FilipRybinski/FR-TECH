using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Identity.Application.Security;
using Identity.Core.DTO;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Shared.Core.Access;
using Shared.Core.Configuration;

namespace Identity.Infrastructure.Authorization;

internal sealed class Authenticator(IOptions<ExternalAuthorizationConfiguration> options, TimeProvider timeProvider)
    : IAuthenticator
{
    private readonly string _audience = options.Value.Audience;
    private readonly TimeSpan _expiry = options.Value.TokenLifetime;
    private readonly string _issuer = options.Value.Issuer;
    private readonly JwtSecurityTokenHandler _jwtSecurityTokenHandler = new JwtSecurityTokenHandler();
    private readonly SigningCredentials _signingCredentials = new(
        new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Value.SigningKey)),
        SecurityAlgorithms.HmacSha256);

    public JwtDto CreateToken(Guid id, string roleName, Guid accessStamp, IEnumerable<string> deniedModules, Guid? sessionId)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var expires = now.Add(_expiry);
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier,id.ToString()),
            new(JwtRegisteredClaimNames.Sub, id.ToString()),
            new(JwtRegisteredClaimNames.UniqueName, id.ToString()),
            new(ClaimTypes.Role, roleName),
            new(AccessClaims.AccessStamp, accessStamp.ToString()),
        };
        if (sessionId is { } sid)
        {
            claims.Add(new Claim(SessionClaims.SessionId, sid.ToString()));
        }

        claims.AddRange(deniedModules.Select(module => new Claim(AccessClaims.DeniedModule, module)));

        var jwt = new JwtSecurityToken(_issuer, _audience, claims, now, expires, _signingCredentials);
        var accessToken = _jwtSecurityTokenHandler.WriteToken(jwt);

        return new JwtDto
        {
            AccessToken = accessToken
        };
    }
}