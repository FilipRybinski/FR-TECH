using System.Net;
using Gateway.Api.ReverseProxy;
using Gateway.Api.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Cors = Gateway.Api.CORS.Extensions;
using Edge = Gateway.Api.Security.Extensions;

namespace FrTech.Gateway.Tests.Unit;

public class EdgeSecurityTests
{
    private static readonly IReadOnlySet<string> Origins =
        new HashSet<string>(["https://fr-tech.pl", "https://localhost"], StringComparer.OrdinalIgnoreCase);

    [Theory]
    [InlineData("https://fr-tech.pl", true)]
    [InlineData("https://FR-TECH.pl/", true)]
    [InlineData("https://localhost", true)]
    [InlineData("https://localhost.attacker.example", false)]
    [InlineData("https://fr-tech.pl.attacker.example", false)]
    [InlineData("http://fr-tech.pl", false)]
    [InlineData("", false)]
    public void Cors_allows_only_exact_origins(string origin, bool allowed) =>
        Assert.Equal(allowed, Cors.IsAllowedOrigin(Origins, origin));

    [Theory]
    [InlineData("/Identity/internal/users/batch", true)]
    [InlineData("/Identity/Internal/access-changes", true)]
    [InlineData("/identity/%69nternal/users", true)]
    [InlineData("/Identity/SignIn", false)]
    [InlineData("/PhotoDrop/events", false)]
    [InlineData("/Notification/internalnews", false)]
    public void Internal_endpoints_are_not_reachable_through_the_gateway(string path, bool blocked) =>
        Assert.Equal(blocked, InternalPathBlocker.IsInternalPath(new PathString(path)));

    private static readonly string[] Rollback =
    [
        "/Identity/SignUp", "/Identity/ForgotPassword", "/Identity/ResetPassword", "/Identity/SendSetPasswordLink",
        "/Identity/admin/users/{id}/confirm-email", "/Identity/admin/users/{id}/resend-confirmation", "/Identity/admin/users/bulk",
    ];

    [Theory]
    [InlineData("/Identity/ConfirmEmail", true)]
    [InlineData("/identity/confirmemail", true)]
    [InlineData("/Identity/ConfirmEmail/", true)]
    [InlineData("/Identity/ConfirmEmail/anything", true)]
    [InlineData("/Identity/%43onfirmEmail", true)]
    [InlineData("/Identity/ResendConfirmationEmail", true)]
    [InlineData("/Identity/ConfirmEmailChange", false)]
    [InlineData("/Identity/SignIn", false)]
    [InlineData("/Identity/SignUp", false)]
    [InlineData("/", false)]
    public void Removed_endpoints_are_closed_in_code_and_nothing_else_is(string path, bool closed) =>
        Assert.Equal(closed, ClosedPathBlocker.IsClosed(new PathString(path), null));

    [Theory]
    [InlineData("/Identity/SignUp", true)]
    [InlineData("/Identity/SignUp/Code", true)]
    [InlineData("/Identity/ResetPassword", true)]
    [InlineData("/Identity/admin/users/0193a1b2/confirm-email", true)]
    [InlineData("/Identity/admin/users/0193a1b2/resend-confirmation", true)]
    [InlineData("/Identity/admin/users/bulk", true)]
    [InlineData("/Identity/admin/users/0193a1b2/block", false)]
    [InlineData("/Identity/admin/users", false)]
    [InlineData("/Identity/SignIn", false)]
    [InlineData("/Identity/SignIn/Code/Request", false)]
    [InlineData("/Identity/ConfirmEmailChange", false)]
    public void The_configured_list_closes_a_path_and_its_subpaths(string path, bool closed) =>
        Assert.Equal(closed, ClosedPathBlocker.IsClosed(new PathString(path), Rollback));

    [Fact]
    public void An_empty_or_missing_list_cannot_reopen_the_removed_endpoints()
    {
        Assert.True(ClosedPathBlocker.IsClosed(new PathString("/Identity/ConfirmEmail"), []));
        Assert.True(ClosedPathBlocker.IsClosed(new PathString("/Identity/ResendConfirmationEmail"), ["/Other"]));
    }

    [Fact]
    public async Task The_middleware_answers_404_for_a_closed_path_without_calling_the_next_step()
    {
        var reached = new List<string>();
        var builder = new ApplicationBuilder(new ServiceCollection().BuildServiceProvider());
        builder.UseClosedPathBlocker(["/Identity/SignUp"]);
        builder.Run(context =>
        {
            reached.Add(context.Request.Path.Value!);
            return Task.CompletedTask;
        });
        var pipeline = builder.Build();

        foreach (var path in new[] { "/Identity/ConfirmEmail", "/Identity/ResendConfirmationEmail", "/Identity/SignUp", "/Identity/SignIn" })
        {
            var context = new DefaultHttpContext();
            context.Request.Path = path;
            await pipeline(context);
            Assert.Equal(path == "/Identity/SignIn" ? 200 : 404, context.Response.StatusCode);
        }

        Assert.Equal(["/Identity/SignIn"], reached);
    }

    [Fact]
    public void Ipv6_clients_share_a_key_per_64_network()
    {
        var first = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse("2001:db8:1:2:aaaa::1") } };
        var second = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse("2001:db8:1:2:bbbb::9") } };
        var mapped = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse("::ffff:203.0.113.7") } };

        Assert.Equal(Edge.ClientKey(first), Edge.ClientKey(second));
        Assert.Equal("203.0.113.7", Edge.ClientKey(mapped));
    }
}

/// <summary>Who may tell the Gateway the client address (X-Forwarded-For): only the listed proxies, and only for the configured hops.</summary>
public class ForwardedHeadersTrustTests
{
    private const string NginxNetwork = "172.30.0.0/24";
    private const string ExternalProxy = "198.51.100.2";

    private static async Task<IPAddress?> ClientSeenAsync(string peer, string? forwardedFor, ForwardedHeadersConfiguration configuration)
    {
        var options = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions();
        Edge.ConfigureForwardedHeaders(options, configuration);
        var middleware = new Microsoft.AspNetCore.HttpOverrides.ForwardedHeadersMiddleware(
            _ => Task.CompletedTask, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
            Microsoft.Extensions.Options.Options.Create(options));
        var context = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse(peer) } };
        if (forwardedFor is not null)
        {
            context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        }

        await middleware.Invoke(context);
        return context.Connection.RemoteIpAddress;
    }

    private static ForwardedHeadersConfiguration Chain => new() { TrustedProxies = [NginxNetwork, ExternalProxy], ForwardLimit = 2 };

    [Fact]
    public async Task The_real_client_is_read_through_nginx_and_the_external_proxy() =>
        Assert.Equal(IPAddress.Parse("203.0.113.7"), await ClientSeenAsync("172.30.0.5", $"203.0.113.7, {ExternalProxy}", Chain));

    [Fact]
    public async Task Entries_a_client_added_in_front_of_the_real_one_are_not_believed() =>
        // The client sent "6.6.6.6", the external proxy appended the real address, nginx appended the proxy: two hops are read.
        Assert.Equal(IPAddress.Parse("203.0.113.7"), await ClientSeenAsync("172.30.0.5", $"6.6.6.6, 203.0.113.7, {ExternalProxy}", Chain));

    [Fact]
    public async Task A_neighbour_on_a_private_network_that_is_not_listed_cannot_set_the_client_address()
    {
        // 10.5.5.5 and 172.30.1.9 are private but not trusted proxies: the header is ignored and the sender is the client.
        Assert.Equal(IPAddress.Parse("10.5.5.5"), await ClientSeenAsync("10.5.5.5", "1.2.3.4", Chain));
        Assert.Equal(IPAddress.Parse("172.30.1.9"), await ClientSeenAsync("172.30.1.9", "1.2.3.4", Chain));
    }

    [Fact]
    public async Task Without_a_list_forwarded_headers_are_ignored_even_from_loopback()
    {
        var none = new ForwardedHeadersConfiguration();

        Assert.Equal(IPAddress.Parse("172.30.0.5"), await ClientSeenAsync("172.30.0.5", "1.2.3.4", none));
        Assert.Equal(IPAddress.Parse("127.0.0.1"), await ClientSeenAsync("127.0.0.1", "1.2.3.4", none));
    }

    [Fact]
    public async Task The_default_reads_one_hop_even_when_two_proxies_are_listed()
    {
        var defaults = new ForwardedHeadersConfiguration { TrustedProxies = [NginxNetwork, ExternalProxy] };

        Assert.Equal(IPAddress.Parse(ExternalProxy), await ClientSeenAsync("172.30.0.5", $"203.0.113.7, {ExternalProxy}", defaults));
    }

    [Fact]
    public async Task A_proxy_that_is_not_listed_is_the_address_the_limits_count()
    {
        // Only the nginx network is listed: the external proxy is the last unknown hop, so it is taken as the client.
        var nginxOnly = new ForwardedHeadersConfiguration { TrustedProxies = [NginxNetwork] };

        Assert.Equal(IPAddress.Parse(ExternalProxy), await ClientSeenAsync("172.30.0.5", $"203.0.113.7, {ExternalProxy}", nginxOnly));
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("10.0.0.0/33")]
    [InlineData("10.0.0.1/24/1")]
    public void An_entry_that_is_not_an_address_or_a_network_stops_the_start(string entry) =>
        Assert.Throws<InvalidOperationException>(() => Edge.ConfigureForwardedHeaders(
            new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions(), new ForwardedHeadersConfiguration { TrustedProxies = [entry] }));
}

/// <summary>The hourly limit of code requests per IP, on top of the per-minute one.</summary>
public class HourlyAccountLimitTests
{
    private static DefaultHttpContext Post(string path, string ip, string method = "POST")
    {
        var context = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse(ip) } };
        context.Request.Method = method;
        context.Request.Path = path;
        return context;
    }

    private static bool Allowed(System.Threading.RateLimiting.PartitionedRateLimiter<HttpContext> limiter, HttpContext context)
    {
        using var lease = limiter.AttemptAcquire(context);
        return lease.IsAcquired;
    }

    /// <summary>The minute limit (5) is lifted so that the hour limit (30) is what stops the client.</summary>
    private static RateLimitingConfiguration Config() => new()
    {
        AccountPerIpPerMinute = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["/Identity/SignIn/Code/Request"] = 1000 },
    };

    [Fact]
    public void The_31st_code_request_of_an_hour_from_one_address_is_refused_and_another_address_is_not()
    {
        using var limiter = Edge.CreateGlobalLimiter(Config());

        for (var i = 0; i < 30; i++)
        {
            Assert.True(Allowed(limiter, Post("/Identity/SignIn/Code/Request", "203.0.113.5")), $"request {i + 1}");
        }

        Assert.False(Allowed(limiter, Post("/Identity/SignIn/Code/Request", "203.0.113.5")));
        Assert.True(Allowed(limiter, Post("/Identity/SignIn/Code/Request", "203.0.113.6")));
    }

    [Fact]
    public void The_hour_limit_counts_only_code_requests_not_other_account_posts_or_gets()
    {
        using var limiter = Edge.CreateGlobalLimiter(Config());
        for (var i = 0; i < 30; i++)
        {
            Assert.True(Allowed(limiter, Post("/Identity/SignIn/Code/Request", "203.0.113.5")));
        }

        Assert.True(Allowed(limiter, Post("/Identity/SignIn/Code", "203.0.113.5")));
        Assert.True(Allowed(limiter, Post("/Identity/SignIn/Code/Request", "203.0.113.5", "GET")));
    }

    [Fact]
    public void The_minute_limit_still_stops_a_burst_of_six()
    {
        using var limiter = Edge.CreateGlobalLimiter(new RateLimitingConfiguration());
        var results = Enumerable.Range(0, 6).Select(_ => Allowed(limiter, Post("/Identity/SignIn/Code/Request", "203.0.113.9"))).ToArray();

        Assert.Equal([true, true, true, true, true, false], results);
    }

    [Theory]
    [InlineData("/Identity/Reauth/Password", 10)]
    [InlineData("/Identity/Reauth/EmailCode", 10)]
    [InlineData("/Identity/Reauth/TwoFactor", 10)]
    [InlineData("/Identity/Reauth/EmailCode/Request", 5)]
    public void The_confirmation_dialog_posts_have_a_per_address_minute_limit(string path, int limit)
    {
        using var limiter = Edge.CreateGlobalLimiter(new RateLimitingConfiguration());
        var results = Enumerable.Range(0, limit + 1).Select(_ => Allowed(limiter, Post(path, "203.0.113.20"))).ToArray();

        Assert.All(results.Take(limit), Assert.True);
        Assert.False(results[^1]);
    }

    [Fact]
    public void The_61st_dashboard_save_of_a_minute_is_refused_while_reads_and_other_addresses_are_not()
    {
        using var limiter = Edge.CreateGlobalLimiter(new RateLimitingConfiguration());
        var results = Enumerable.Range(0, 61).Select(_ => Allowed(limiter, Post("/Identity/Dashboard", "203.0.113.30", "PUT"))).ToArray();

        Assert.All(results.Take(60), Assert.True);
        Assert.False(results[^1]);
        Assert.True(Allowed(limiter, Post("/Identity/Dashboard", "203.0.113.30", "GET")));
        Assert.True(Allowed(limiter, Post("/Identity/Dashboard", "203.0.113.31", "PUT")));
    }
}
