namespace Identity.Core.Entities;

/// <summary>
/// One sign-in on one device (docs/ARCHITECTURE.md § 3.2 D-U7): the token family of <see cref="RefreshToken"/>, with what
/// the settings show about it. <see cref="Id"/> is the family id and the <c>sid</c> claim of its session tokens.
/// </summary>
public sealed class UserSession
{
    public const int UserAgentMaxLength = 512;
    public const int NameMaxLength = 64;
    public const int IpAddressMaxLength = 45;

    private UserSession()
    {
    }

    public UserSession(Guid id, Guid userId, SessionMethod method, SessionClient client, string? ipAddress,
        DateTime createdAt, DateTime endsAt)
    {
        Id = id;
        UserId = userId;
        Method = method;
        Browser = Limit(client.Browser, NameMaxLength);
        Os = Limit(client.Os, NameMaxLength);
        Device = client.Device;
        UserAgent = client.UserAgent is null ? null : Limit(client.UserAgent, UserAgentMaxLength);
        IpAddress = ipAddress is null ? null : Limit(ipAddress, IpAddressMaxLength);
        CreatedAt = createdAt;
        LastSeenAt = createdAt;
        EndsAt = endsAt;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public SessionMethod Method { get; private set; }
    public string Browser { get; private set; } = string.Empty;
    public string Os { get; private set; } = string.Empty;
    public SessionDevice Device { get; private set; }
    public string? UserAgent { get; private set; }
    public string? IpAddress { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary>Last renewal of the session token (at most one write per minute).</summary>
    public DateTime LastSeenAt { get; private set; }

    /// <summary>Hard end of the sign-in (the family's end).</summary>
    public DateTime EndsAt { get; private set; }

    public DateTime? RevokedAt { get; private set; }

    private static string Limit(string value, int max) => value.Length <= max ? value : value[..max];
}

public enum SessionMethod
{
    Password,
    Google,

    /// <summary>"Zaloguj kodem z e-maila" (D-U11).</summary>
    EmailCode,
}

public enum SessionDevice
{
    Desktop,
    Mobile,
    Tablet,
}

/// <summary>What the User-Agent says about the device of a sign-in.</summary>
public sealed record SessionClient(string Browser, string Os, SessionDevice Device, string? UserAgent);
