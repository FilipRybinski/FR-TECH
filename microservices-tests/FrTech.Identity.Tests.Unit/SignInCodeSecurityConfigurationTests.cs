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

namespace FrTech.Identity.Tests.Unit;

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
    public async Task D20_both_issuing_calls_refuse_every_credential_except_the_mailers_own()
    {
        var mailerKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var internalKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var userKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var configuration = new ConfigurationManager();
        configuration[$"{nameof(InternalAuthorizationConfiguration)}:SigningKey"] = internalKey;
        var section = configuration.GetSection(SignInCodeIssuerAuthorizationConfiguration.SectionName);
        section["Issuer"] = "test-mailer";
        section["Audience"] = "test-identity-delivery";
        section["SigningKey"] = mailerKey;
        await using var provider = new ServiceCollection().AddLogging().AddSignInCodeIssuerAuthorization(configuration)
            .BuildServiceProvider();

        // Both calls sit on one service with one class-level policy, and neither opts out of it.
        var type = typeof(SignInCodeIssuerGrpcService);
        Assert.Equal(AuthPolicies.SignInCodeIssuer, Assert.IsType<AuthorizeAttribute>(
            Assert.Single(type.GetCustomAttributes(typeof(AuthorizeAttribute), true))).Policy);
        foreach (var call in new[] { "IssueSignInCode", "IssueSignUpLink" })
        {
            var method = type.GetMethod(call)!;
            Assert.Empty(method.GetCustomAttributes(typeof(AllowAnonymousAttribute), true));
            Assert.Empty(method.GetCustomAttributes(typeof(AuthorizeAttribute), true));
        }

        var use = AuthPolicies.SignInCodeIssuerTokenUse;
        Assert.True(await AllowedAsync(mailerKey, "test-mailer", "test-identity-delivery", use), "the Mailer credential");
        Assert.False(await AllowedAsync(internalKey, "test-mailer", "test-identity-delivery", use), "another service (internal key)");
        Assert.False(await AllowedAsync(internalKey, "test-mailer", "test-identity-delivery", AuthPolicies.InternalTokenUse), "internal key and use");
        Assert.False(await AllowedAsync(userKey, "test-mailer", "test-identity-delivery", use), "a user or admin key");
        Assert.False(await AllowedAsync(mailerKey, "test-mailer", "another-audience", use), "wrong audience");
        Assert.False(await AllowedAsync(mailerKey, "another-issuer", "test-identity-delivery", use), "wrong issuer");
        Assert.False(await AllowedAsync(mailerKey, "test-mailer", "test-identity-delivery", AuthPolicies.InternalTokenUse), "wrong token use");
        Assert.False(await AllowedAsync(mailerKey, "test-mailer", "test-identity-delivery", null), "no token use");
        Assert.False(await AllowedAsync(null, "", "", null), "no token");

        async Task<bool> AllowedAsync(string? key, string issuer, string audience, string? tokenUse)
        {
            await using var scope = provider.CreateAsyncScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            if (key is not null)
            {
                var now = DateTime.UtcNow;
                var credential = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
                var claims = tokenUse is null ? [] : new[] { new Claim(AuthPolicies.TokenUseClaim, tokenUse) };
                var token = new JwtSecurityToken(issuer, audience, claims, now.AddSeconds(-1), now.AddMinutes(1), credential);
                context.Request.Headers.Authorization = $"Bearer {new JwtSecurityTokenHandler().WriteToken(token)}";
            }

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
