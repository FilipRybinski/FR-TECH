using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Grpc.Core;
using InternalClient.Exceptions;
using Microsoft.IdentityModel.Tokens;
using Shared.Core.Configuration;
using Shared.Core.Policies;

namespace InternalClient.Tokens;

/// <summary>
/// Credentials of Mailer's call for a sign-in code: a short token signed with the key only Mailer and Identity hold
/// (<see cref="SignInCodeIssuerAuthorizationConfiguration"/>), not the internal token every service has.
/// </summary>
public sealed class SignInCodeIssuerCallOptions(SignInCodeIssuerAuthorizationConfiguration settings, TimeProvider timeProvider)
{
    private static readonly string ServiceName = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "unknown-service";

    private readonly JwtSecurityTokenHandler _handler = new();
    private readonly SigningCredentials _credentials = new(
        new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SigningKey)), SecurityAlgorithms.HmacSha256);

    public DateTime Deadline => timeProvider.GetUtcNow().UtcDateTime.AddSeconds(10);

    public Metadata CreateHeaders()
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, ServiceName),
            new(AuthPolicies.TokenUseClaim, AuthPolicies.SignInCodeIssuerTokenUse),
        };
        var jwt = new JwtSecurityToken(settings.Issuer, settings.Audience, claims, now, now.Add(settings.TokenLifetime), _credentials);
        return new Metadata { { "authorization", $"Bearer {_handler.WriteToken(jwt)}" } };
    }

    public async Task<T> InvokeAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (RpcException exception) when (exception.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            throw new InternalClientException();
        }
    }
}
