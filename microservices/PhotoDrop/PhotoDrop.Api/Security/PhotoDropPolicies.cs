using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Shared.Core.Access;
using Shared.Core.Policies;
using IPNetwork = System.Net.IPNetwork;

namespace PhotoDrop.Api.Security;

public static class PhotoDropPolicies
{
    public const string Module = "PhotoDropModule";
    public const string ModuleKey = "photo-drop";

    /// <summary>
    /// The module API checks access without asking Identity: the session JWT carries one <c>denied_module</c> claim per
    /// blocked module, and a change renews the access stamp, so older tokens are refused (decision D2).
    /// </summary>
    public static IServiceCollection AddPhotoDropPolicies(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder().AddPolicy(Module, policy => policy
            .AddAuthenticationSchemes(AuthPolicies.External)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => !context.User.HasClaim(AccessClaims.DeniedModule, ModuleKey)));
        return services;
    }

    /// <summary>
    /// The client IP for the guest limits comes from <c>X-Forwarded-For</c> set by the Gateway, trusted only from private
    /// networks (Docker, the host), so a guest cannot pick their own address.
    /// </summary>
    public static IServiceCollection AddTrustedForwardedHeaders(this IServiceCollection services)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 3;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var network in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8", "::1/128", "fc00::/7" })
            {
                options.KnownIPNetworks.Add(IPNetwork.Parse(network));
            }
        });
        return services;
    }

    /// <summary>Key of the per-IP limits; IPv6 clients are grouped by /64 (one home network).</summary>
    public static string ClientKey(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            var bytes = address.GetAddressBytes();
            Array.Clear(bytes, 8, 8);
            address = new IPAddress(bytes);
        }

        return address.ToString();
    }
}
