namespace Gateway.Api.Security;

/// <summary>
/// Section <c>ForwardedHeadersConfiguration</c>: which proxies may tell the Gateway the client's address. Without it only
/// forwarded headers are ignored and rate limits count the address of the direct peer.
/// </summary>
public sealed class ForwardedHeadersConfiguration
{
    /// <summary>
    /// The proxies in front of the Gateway: single addresses or networks (<c>172.30.0.0/24</c>). List exactly the Compose
    /// network of the web (nginx) container and the external reverse proxy; never a whole private range, because then any
    /// workload on the network could set the client address of a request.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>
    /// Number of trusted hops. Set to two explicitly when both nginx and the external edge proxy are trusted.
    /// </summary>
    public int ForwardLimit { get; set; } = 1;
}
