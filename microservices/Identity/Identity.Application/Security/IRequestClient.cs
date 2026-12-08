namespace Identity.Application.Security;

/// <summary>The device of the current request, for the list of sessions (D-U7).</summary>
public interface IRequestClient
{
    string? UserAgent { get; }

    /// <summary>The client's address as seen by Identity (behind the Gateway: from <c>X-Forwarded-For</c>).</summary>
    string? IpAddress { get; }
}
