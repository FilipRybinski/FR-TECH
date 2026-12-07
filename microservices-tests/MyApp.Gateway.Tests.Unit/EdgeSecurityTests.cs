using System.Net;
using Gateway.Api.ReverseProxy;
using Microsoft.AspNetCore.Http;
using Cors = Gateway.Api.CORS.Extensions;
using Edge = Gateway.Api.Security.Extensions;

namespace MyApp.Gateway.Tests.Unit;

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
