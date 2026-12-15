using InternalClient.Grpc;
using InternalClient.Grpc.ActionTokens;
using InternalClient.Grpc.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using InternalClient.Tokens;
using Shared.Core.Configuration;

namespace InternalClient;

public static class Extensions
{
    public static IServiceCollection AddInternalClient(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IInternalTokenFactory, InternalTokenFactory>();
        services.AddSingleton<InternalCallOptions>();
        services.AddGrpcClient<ActionTokenRpc.ActionTokenRpcClient>(options =>
            options.Address = ReadAddress(configuration, "ActionTokensAddress"));
        services.AddGrpcClient<IdentityRpc.IdentityRpcClient>(options =>
            options.Address = ReadAddress(configuration, "IdentityAddress"));
        return services;
    }

    /// <summary>
    /// Mailer only: the credential and the client of the call that fetches a sign-in code (its own key, see
    /// <see cref="SignInCodeIssuerCallOptions"/>). Fails at start when the credential is missing or weak.
    /// </summary>
    public static IServiceCollection AddSignInCodeIssuerClient(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = SignInCodeIssuerAuthorizationConfiguration.Load(key => configuration[key]);
        services.AddSingleton(settings);
        services.AddSingleton<SignInCodeIssuerCallOptions>();
        services.AddGrpcClient<SignInCodeIssuerRpc.SignInCodeIssuerRpcClient>(options =>
            options.Address = ReadAddress(configuration, "IdentityAddress"));
        return services;
    }

    private static Uri ReadAddress(IConfiguration configuration, string name)
    {
        var key = $"InternalGrpcConfiguration:{name}";
        return Uri.TryCreate(configuration[key], UriKind.Absolute, out var address) && address.Scheme is "http" or "https"
            ? address
            : throw new InvalidOperationException($"{key} must be an absolute HTTP or HTTPS address");
    }
}
