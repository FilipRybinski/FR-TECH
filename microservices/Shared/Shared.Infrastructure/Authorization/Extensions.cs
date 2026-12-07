using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shared.Infrastructure.Access;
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

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IAccessStampRegistry, AccessStampRegistry>();

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddCookie(c => c.Cookie.Name = "token")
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