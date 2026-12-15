using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Identity.Api.Grpc;
using Identity.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Shared.Core.Configuration;
using Shared.Core.Policies;
using Shared.Infrastructure.Authorization;

namespace MyApp.Identity.Tests.Unit;

public sealed class SignInCodeSecurityConfigurationTests
{
    [Fact]
    public async Task The_delivery_endpoint_accepts_only_the_dedicated_mailer_credential()
    {
        var mailerKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var internalKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var configuration = new ConfigurationManager();
        configuration[$"{nameof(InternalAuthorizationConfiguration)}:SigningKey"] = internalKey;
        var section = configuration.GetSection(SignInCodeIssuerAuthorizationConfiguration.SectionName);
        section["Issuer"] = "test-mailer";
        section["Audience"] = "test-identity-delivery";
        section["SigningKey"] = mailerKey;

        var services = new ServiceCollection().AddLogging().AddSignInCodeIssuerAuthorization(configuration);
        await using var provider = services.BuildServiceProvider();
        var attribute = Assert.Single(typeof(SignInCodeIssuerGrpcService).GetCustomAttributes(typeof(AuthorizeAttribute), true));
        var policyName = Assert.IsType<AuthorizeAttribute>(attribute).Policy;
        Assert.Equal(AuthPolicies.SignInCodeIssuer, policyName);
        var policies = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        var policy = await policies.GetPolicyAsync(AuthPolicies.SignInCodeIssuer);
        Assert.Equal(AuthPolicies.SignInCodeIssuer, Assert.Single(Assert.IsType<AuthorizationPolicy>(policy).AuthenticationSchemes));

        Assert.True(await IsAllowedAsync(mailerKey, AuthPolicies.SignInCodeIssuerTokenUse));
        Assert.False(await IsAllowedAsync(internalKey, AuthPolicies.InternalTokenUse));

        async Task<bool> IsAllowedAsync(string key, string use)
        {
            await using var scope = provider.CreateAsyncScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            var now = DateTime.UtcNow;
            var credential = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
            var token = new JwtSecurityToken(section["Issuer"], section["Audience"], [new Claim(AuthPolicies.TokenUseClaim, use)],
                now.AddSeconds(-1), now.AddMinutes(1), credential);
            context.Request.Headers.Authorization = $"Bearer {new JwtSecurityTokenHandler().WriteToken(token)}";
            var auth = await context.AuthenticateAsync(AuthPolicies.SignInCodeIssuer);
            return auth.Principal is { } principal
                && (await scope.ServiceProvider.GetRequiredService<IAuthorizationService>()
                    .AuthorizeAsync(principal, resource: null, AuthPolicies.SignInCodeIssuer)).Succeeded;
        }
    }

    [Fact]
    public void Production_Identity_requires_a_persistent_key_directory()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Production });
        builder.Configuration["GoogleLoginConfiguration:KeyDirectory"] = " ";

        var error = Assert.Throws<InvalidOperationException>(() =>
            builder.Services.AddIdentityDataProtection(builder.Configuration, builder.Environment));

        Assert.Contains("GoogleLoginConfiguration:KeyDirectory", error.Message);
        Assert.Contains("Production", error.Message);
    }
}
