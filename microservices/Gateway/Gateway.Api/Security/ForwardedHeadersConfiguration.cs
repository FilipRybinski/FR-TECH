namespace Gateway.Api.Security;

/// <summary>
/// Section <c>ForwardedHeadersConfiguration</c>: which proxies may tell the Gateway the client's address. Without it only
/// loopback is trusted, so a header sent by anyone else is ignored and every request is counted under the address it
/// really came from (rate limits then treat all users behind one proxy as one, so set the section on every deployment).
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
    /// How many proxies are in the chain. Two by default: the external reverse proxy (which sets the header from the real
    /// connection) and the nginx container of the web app (which appends the address it saw). A higher value would let a
    /// client choose its address with entries of its own, a lower one counts all clients under the proxy's address.
    /// </summary>
    public int ForwardLimit { get; set; } = 2;
}
