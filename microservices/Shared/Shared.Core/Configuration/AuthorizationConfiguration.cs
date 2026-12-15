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

/// <summary>
/// The credential of the call "give me the sign-in code for this request" (docs/ARCHITECTURE.md § 3.2 D-U11). It has its own
/// signing key, set only in <c>MAILER_SETTINGS</c> (to sign) and <c>IDENTITY_SETTINGS</c> (to check), so the internal token
/// every other service holds cannot fetch a code. The section is not part of the shared settings.
/// </summary>
public sealed class SignInCodeIssuerAuthorizationConfiguration : AuthorizationConfiguration
{
    public const string SectionName = nameof(SignInCodeIssuerAuthorizationConfiguration);
    public const int MinimumSigningKeyBytes = 32;

    /// <summary>A token is made for one call, so it is short-lived.</summary>
    public static readonly TimeSpan DefaultExpiry = TimeSpan.FromMinutes(1);

    public static readonly TimeSpan MaximumExpiry = TimeSpan.FromMinutes(5);

    public TimeSpan TokenLifetime => Expiry ?? DefaultExpiry;

    /// <summary>
    /// Reads and checks the section (<paramref name="get"/> maps a configuration key such as <c>Section:signingKey</c> to its
    /// value). Fails at start with a message that says what to set: issuer, audience, a key of at least
    /// <see cref="MinimumSigningKeyBytes"/> bytes that differs from the session and the internal keys, and a short lifetime.
    /// </summary>
    public static SignInCodeIssuerAuthorizationConfiguration Load(Func<string, string?> get)
    {
        string Value(string section, string name) => get($"{section}:{name}") ?? string.Empty;

        var settings = new SignInCodeIssuerAuthorizationConfiguration
        {
            Issuer = Value(SectionName, "issuer"),
            Audience = Value(SectionName, "audience"),
            SigningKey = Value(SectionName, "signingKey"),
        };
        var expiry = Value(SectionName, "expiry");
        if (expiry.Length > 0)
        {
            settings.Expiry = TimeSpan.TryParse(expiry, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : TimeSpan.Zero;
        }

        const string Hint = " Only Mailer and Identity hold this credential: set it in MAILER_SETTINGS and IDENTITY_SETTINGS (docs/PRODUCTION-DEPLOYMENT.md).";
        if (settings.Issuer.Length == 0 || settings.Audience.Length == 0)
        {
            throw new InvalidOperationException($"{SectionName}.Issuer and .Audience must be set." + Hint);
        }

        if (System.Text.Encoding.UTF8.GetByteCount(settings.SigningKey) < MinimumSigningKeyBytes)
        {
            throw new InvalidOperationException($"{SectionName}.SigningKey must be at least {MinimumSigningKeyBytes} bytes long." + Hint);
        }

        if (settings.Expiry is { } lifetime && (lifetime <= TimeSpan.Zero || lifetime > MaximumExpiry))
        {
            throw new InvalidOperationException($"{SectionName}.Expiry must be between 00:00:01 and {MaximumExpiry}.");
        }

        foreach (var other in new[] { nameof(ExternalAuthorizationConfiguration), nameof(InternalAuthorizationConfiguration) })
        {
            if (string.Equals(Value(other, "signingKey"), settings.SigningKey, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"{SectionName} must use a signing key different from {other}.");
            }
        }

        return settings;
    }
}
