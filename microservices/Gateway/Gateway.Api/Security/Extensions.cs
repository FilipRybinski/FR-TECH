using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace Gateway.Api.Security;

/// <summary>
/// Client address and per-IP limits at the edge.
/// <para>
/// The client IP: nginx (frontend container) appends it to <c>X-Forwarded-For</c>; it is trusted only from private
/// networks, so a client cannot choose its own address. YARP then sets <c>X-Forwarded-For</c> to this address for the
/// services (PhotoDrop's guest limits read it), instead of the address of the nginx container.
/// </para>
/// <para>
/// Limits (<see cref="RateLimitingConfiguration"/>): a general budget per IP for every request, so one client cannot
/// saturate the services, and a small one for the anonymous account endpoints of Identity (they send e-mails or check
/// secrets; sign-in also has its per-address lockout in Identity). Answer: 429 with <c>Retry-After</c>, body like the
/// services' errors. Limits are per Gateway instance.
/// </para>
/// </summary>
internal static class Extensions
{
    public static IServiceCollection AddEdgeSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        var limits = configuration.GetSection(nameof(RateLimitingConfiguration)).Get<RateLimitingConfiguration>()
                     ?? new RateLimitingConfiguration();

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 2;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var network in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8", "::1/128", "fc00::/7" })
            {
                options.KnownIPNetworks.Add(IPNetwork.Parse(network));
            }
        });

        var accountLimits = new Dictionary<string, int>(limits.AccountPerIpPerMinute, StringComparer.OrdinalIgnoreCase);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                // Every request: a token bucket per IP, generous because guests of one venue often share an address.
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    !limits.Enabled || IsWebSocket(context)
                        ? RateLimitPartition.GetNoLimiter(string.Empty)
                        : RateLimitPartition.GetTokenBucketLimiter($"all:{ClientKey(context)}", _ => new TokenBucketRateLimiterOptions
                        {
                            TokenLimit = limits.BurstPerIp,
                            TokensPerPeriod = Math.Max(1, limits.RequestsPerIpPerMinute / 6),
                            ReplenishmentPeriod = TimeSpan.FromSeconds(10),
                            QueueLimit = 0,
                        })),
                // Anonymous account endpoints: they send e-mails or check secrets, so a small budget per minute.
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                {
                    var path = context.Request.Path.Value?.TrimEnd('/') ?? string.Empty;
                    if (!limits.Enabled || !HttpMethods.IsPost(context.Request.Method) || !accountLimits.TryGetValue(path, out var limit))
                    {
                        return RateLimitPartition.GetNoLimiter(string.Empty);
                    }

                    return RateLimitPartition.GetFixedWindowLimiter($"account:{path.ToLowerInvariant()}:{ClientKey(context)}",
                        _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
                }));
            options.OnRejected = async (context, cancellationToken) =>
            {
                var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var value) ? value : TimeSpan.FromSeconds(10);
                context.HttpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                await context.HttpContext.Response.WriteAsJsonAsync(new { code = "TOO_MANY_ATTEMPTS", reason = Reason(context.HttpContext) },
                    cancellationToken);
            };
        });
        return services;
    }

    private static bool IsWebSocket(HttpContext context) => context.WebSockets.IsWebSocketRequest;

    /// <summary>Before CORS and the proxy: the client address first, then the limits.</summary>
    public static WebApplication UseEdgeSecurity(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseRateLimiter();
        return app;
    }

    /// <summary>IPv6 clients are grouped by /64 (one home network), like PhotoDrop does.</summary>
    internal static string ClientKey(HttpContext context)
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

    private static string Reason(HttpContext context) =>
        context.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? "Too many attempts. Wait a moment and try again."
            : "Za dużo prób. Odczekaj chwilę i spróbuj ponownie.";
}
