using Identity.Application.Security;
using Microsoft.AspNetCore.Http;

namespace Identity.Infrastructure.Http;

internal sealed class RequestClient(IHttpContextAccessor accessor) : IRequestClient
{
    public string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString() is { Length: > 0 } value ? value : null;

    /// <summary>The first address of X-Forwarded-For (set by the Gateway), else the connection's address.</summary>
    public string? IpAddress
    {
        get
        {
            var context = accessor.HttpContext;
            if (context is null)
            {
                return null;
            }

            var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
            if (!string.IsNullOrWhiteSpace(forwarded))
            {
                return forwarded.Split(',')[0].Trim();
            }

            return context.Connection.RemoteIpAddress?.ToString();
        }
    }
}
