using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace Gateway.Api.Security;

/// <summary>
/// Client address and per-IP limits at the edge.
/// <para>
/// The client IP: the external reverse proxy sets <c>X-Forwarded-For</c> from the real connection and nginx (frontend
/// container) appends the address it saw. Both are trusted only when listed in <c>ForwardedHeadersConfiguration:TrustedProxies</c>
/// (not whole private ranges) and only for <c>ForwardLimit</c> hops, so a client or a neighbour on the network cannot choose its own address. YARP then sets <c>X-Forwarded-For</c> to this address for the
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

        var forwarding = configuration.GetSection(nameof(ForwardedHeadersConfiguration)).Get<ForwardedHeadersConfiguration>()
                         ?? new ForwardedHeadersConfiguration();
        services.Configure<ForwardedHeadersOptions>(options => ConfigureForwardedHeaders(options, forwarding));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = CreateGlobalLimiter(limits);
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

    /// <summary>The chained limiter: all requests per IP, then the account endpoints per minute and per hour.</summary>
    internal static PartitionedRateLimiter<HttpContext> CreateGlobalLimiter(RateLimitingConfiguration limits)
    {
        var accountLimits = new Dictionary<string, int>(limits.AccountPerIpPerMinute, StringComparer.OrdinalIgnoreCase);
        var hourlyLimits = new Dictionary<string, int>(limits.AccountPerIpPerHour, StringComparer.OrdinalIgnoreCase);
        return PartitionedRateLimiter.CreateChained(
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
            AccountWindow(limits, accountLimits, TimeSpan.FromMinutes(1), "account"),
            // The same endpoints per hour (a code request sends an e-mail): a slow client cannot stay under the minute limit all day.
            AccountWindow(limits, hourlyLimits, TimeSpan.FromHours(1), "account-hour"));
    }

    private static PartitionedRateLimiter<HttpContext> AccountWindow(
        RateLimitingConfiguration limits, Dictionary<string, int> perPath, TimeSpan window, string name) =>
        PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            var path = context.Request.Path.Value?.TrimEnd('/') ?? string.Empty;
            var key = path;
            var limit = 0;
            if (!limits.Enabled
                || !(HttpMethods.IsPost(context.Request.Method) && perPath.TryGetValue(path, out limit)
                     || perPath.TryGetValue(key = $"{context.Request.Method.ToUpperInvariant()} {path}", out limit)))
            {
                return RateLimitPartition.GetNoLimiter(string.Empty);
            }

            return RateLimitPartition.GetFixedWindowLimiter($"{name}:{key.ToLowerInvariant()}:{ClientKey(context)}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = window, QueueLimit = 0 });
        });

    /// <summary>
    /// Trusts exactly the configured proxies. A header from any other sender is
    /// ignored; an entry that is not an address or a network stops the start instead of silently trusting nothing.
    /// </summary>
    internal static void ConfigureForwardedHeaders(ForwardedHeadersOptions options, ForwardedHeadersConfiguration configuration)
    {
        if (configuration.ForwardLimit is < 1)
        {
            throw new InvalidOperationException("ForwardedHeadersConfiguration:ForwardLimit must be at least one.");
        }

        options.ForwardedHeaders = ForwardedHeaders.None;
        options.ForwardLimit = configuration.ForwardLimit;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var entry in configuration.TrustedProxies.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim()))
        {
            if (entry.Contains('/') && IPNetwork.TryParse(entry, out var network))
            {
                options.KnownIPNetworks.Add(network);
            }
            else if (!entry.Contains('/') && IPAddress.TryParse(entry, out var address))
            {
                options.KnownProxies.Add(address);
            }
            else
            {
                throw new InvalidOperationException(
                    $"ForwardedHeadersConfiguration:TrustedProxies has an entry that is not an address or a network: '{entry}'.");
            }
        }

        if (options.KnownProxies.Count > 0 || options.KnownIPNetworks.Count > 0)
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        }
    }

    private static bool IsWebSocket(HttpContext context) => context.WebSockets.IsWebSocketRequest;

    /// <summary>Before CORS and the proxy: the client address first, then the limits.</summary>
    public static WebApplication UseEdgeSecurity(this WebApplication app)
    {
        if (app.Configuration.GetSection(nameof(ForwardedHeadersConfiguration)).Get<ForwardedHeadersConfiguration>()?.TrustedProxies
                .Any(entry => !string.IsNullOrWhiteSpace(entry)) != true)
        {
            app.Logger.LogWarning(
                "ForwardedHeadersConfiguration:TrustedProxies is empty: forwarded headers are ignored. Per-IP limits use the direct peer address.");
        }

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
