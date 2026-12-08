using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shared.Infrastructure.Access;
using Shared.Infrastructure.Documentation;
using Shared.Core.Access;
using Shared.Core.Configuration;
using Shared.Core.Policies;

namespace Shared.Infrastructure.Authorization;

internal static class Extensions
{

    public static IServiceCollection ConfigureAuthorization(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ExternalAuthorizationConfiguration>(configuration.GetRequiredSection(nameof(ExternalAuthorizationConfiguration)));
        services.Configure<InternalAuthorizationConfiguration>(configuration.GetRequiredSection(nameof(InternalAuthorizationConfiguration)));
        var externalAuth = configuration.GetOptions<ExternalAuthorizationConfiguration>(nameof(ExternalAuthorizationConfiguration));
        var internalAuth = configuration.GetOptions<InternalAuthorizationConfiguration>(nameof(InternalAuthorizationConfiguration));
        if (!DocumentGeneration.IsRunning)
        {
            EnsureSigningKeys(externalAuth, internalAuth);
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IAccessStampRegistry, AccessStampRegistry>();

        services
            // No default scheme: every policy below names its schemes (the session JWT is read from the "token" cookie).
            .AddAuthentication()
            .AddJwtBearer(AuthPolicies.External, j =>
            {
                ConfigureSessionToken(j, externalAuth);
                j.Events.OnTokenValidated = context =>
                {
                    // Decision D2: a token issued before the user's role, modules or block changed is refused at once.
                    var registry = context.HttpContext.RequestServices.GetRequiredService<IAccessStampRegistry>();
                    var principal = context.Principal;
                    if (principal is not null
                        && Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                        && !registry.IsCurrent(userId, principal.FindFirstValue(AccessClaims.AccessStamp)))
                    {
                        context.Fail("The user's access changed after this token was issued.");
                    }

                    return Task.CompletedTask;
                };
            })
            // Same token, without the stale check: only Identity's IsAuthorized uses it to renew a stale token.
            .AddJwtBearer(AuthPolicies.ExternalSession, j => ConfigureSessionToken(j, externalAuth))
            .AddJwtBearer(AuthPolicies.Internal,j =>
            {
                j.SaveToken = true;
                j.Audience = internalAuth.Audience;
                j.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = internalAuth.Issuer,
                    ClockSkew = TimeSpan.Zero,
                    // Names the identity after its scheme, so the default policy can tell an internal token apart.
                    AuthenticationType = AuthPolicies.Internal,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(internalAuth.SigningKey))
                };
            });
        
        services.AddAuthorization(options =>
        {
            // A session token, or an internal token that carries the internal claim (a session token sent as a Bearer
            // header to the Internal scheme must not pass).
            var defaultPolicy =
                new AuthorizationPolicyBuilder(AuthPolicies.External, AuthPolicies.Internal)
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context => context.User.Identities.Any(identity =>
                        identity.IsAuthenticated
                        && (identity.AuthenticationType != AuthPolicies.Internal
                            || identity.HasClaim(AuthPolicies.TokenUseClaim, AuthPolicies.InternalTokenUse))))
                    .Build();
            options.DefaultPolicy = defaultPolicy;
            
            options.AddPolicy(AuthPolicies.External, policy => policy.AddAuthenticationSchemes(AuthPolicies.External).RequireAuthenticatedUser());
            options.AddPolicy(AuthPolicies.Internal, policy => policy.AddAuthenticationSchemes(AuthPolicies.Internal)
                .RequireAuthenticatedUser()
                .RequireClaim(AuthPolicies.TokenUseClaim, AuthPolicies.InternalTokenUse));
            options.AddPolicy(AuthPolicies.Admin, policy => policy.AddAuthenticationSchemes(AuthPolicies.External)
                .RequireAuthenticatedUser()
                .RequireRole(AuthPolicies.AdministratorRole));
        });
        
        return services;
    }

    /// <summary>HMAC-SHA256 needs a key of at least 256 bits; shorter keys fail only when the first token is signed.</summary>
    internal const int MinimumSigningKeyBytes = 32;

    /// <summary>
    /// Fails at start instead of at the first request: both signing keys present and long enough, and different, so a
    /// session token can never pass as an internal one.
    /// </summary>
    internal static void EnsureSigningKeys(AuthorizationConfiguration external, AuthorizationConfiguration @internal)
    {
        foreach (var (name, settings) in new[]
                 {
                     (nameof(ExternalAuthorizationConfiguration), external),
                     (nameof(InternalAuthorizationConfiguration), @internal)
                 })
        {
            if (Encoding.UTF8.GetByteCount(settings.SigningKey) < MinimumSigningKeyBytes)
            {
                throw new InvalidOperationException(
                    $"{name}.SigningKey must be at least {MinimumSigningKeyBytes} bytes long.");
            }
        }

        if (string.Equals(external.SigningKey, @internal.SigningKey, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "ExternalAuthorizationConfiguration and InternalAuthorizationConfiguration must use different signing keys.");
        }
    }

    private static void ConfigureSessionToken(JwtBearerOptions options, ExternalAuthorizationConfiguration externalAuth)
    {
        options.SaveToken = true;
        options.Audience = externalAuth.Audience;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = externalAuth.Issuer,
            ClockSkew = TimeSpan.Zero,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(externalAuth.SigningKey))
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                context.Token = context.Request.Cookies["token"];
                return Task.CompletedTask;
            }
        };
    }
}