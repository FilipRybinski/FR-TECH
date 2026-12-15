using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Shared.Core.Configuration;
using Shared.Core.Policies;
using Shared.Infrastructure.Documentation;

namespace Shared.Infrastructure.Authorization;

/// <summary>
/// Identity's side of the credential that only Mailer holds (<see cref="AuthPolicies.SignInCodeIssuer"/>): its own
/// authentication scheme and policy, with a signing key that is in no other service's settings.
/// </summary>
public static class SignInCodeIssuerAuthorization
{
    /// <summary>
    /// Registers the scheme and the policy. Fails at start when the section is missing or weak (production must not run
    /// without it), except while the API description is generated.
    /// </summary>
    public static IServiceCollection AddSignInCodeIssuerAuthorization(this IServiceCollection services, IConfiguration configuration)
    {
        if (DocumentGeneration.IsRunning)
        {
            return services;
        }

        var settings = SignInCodeIssuerAuthorizationConfiguration.Load(key => configuration[key]);
        services.AddAuthentication().AddJwtBearer(AuthPolicies.SignInCodeIssuer, options => ConfigureScheme(options, settings));
        services.AddAuthorization(options => options.AddPolicy(AuthPolicies.SignInCodeIssuer, policy => policy
            .AddAuthenticationSchemes(AuthPolicies.SignInCodeIssuer)
            .RequireAuthenticatedUser()
            .RequireClaim(AuthPolicies.TokenUseClaim, AuthPolicies.SignInCodeIssuerTokenUse)));
        return services;
    }

    internal static void ConfigureScheme(JwtBearerOptions options, SignInCodeIssuerAuthorizationConfiguration settings)
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = settings.Issuer,
            ValidAudience = settings.Audience,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            // A token must carry an expiry, and it must be near: this credential is made for one call.
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SigningKey)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        };
    }
}
