namespace Shared.Core.Configuration;

public class AuthorizationConfiguration
{
    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public string SigningKey { get; set; } = string.Empty;
    public TimeSpan? Expiry { get; set; }
}

/// <summary>The session JWT (cookie <c>token</c>): short-lived, renewed by Identity's refresh token.</summary>
public sealed class ExternalAuthorizationConfiguration : AuthorizationConfiguration
{
    /// <summary>Lifetime of a session JWT when <see cref="AuthorizationConfiguration.Expiry"/> is not set (D-S1).</summary>
    public static readonly TimeSpan DefaultExpiry = TimeSpan.FromMinutes(15);

    public TimeSpan TokenLifetime => Expiry ?? DefaultExpiry;
}

public sealed class InternalAuthorizationConfiguration : AuthorizationConfiguration { }
