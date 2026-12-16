using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Identity.Core.Configuration;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

/// <summary>The code made for Mailer, with the address and language of its ticket. Returned to that one caller only.</summary>
public sealed record IssuedSignUpCode(string Email, string Language, string Code);

/// <summary>The link secret made for Mailer. Only its SHA-256 is stored.</summary>
public sealed class IssuedSignUpLink(string email, string language, string token)
{
    public string Email { get; } = email;
    public string Language { get; } = language;
    public string Token { get; } = token;
}

/// <summary>
/// The secrets of the registration tickets (plan §1.2, §1.5). The worker stores a ticket without any secret; the code or the
/// link is made only when Mailer asks for it, is returned to that caller and is never queued or logged. The database keeps
/// an HMAC of the code (random key, kept encrypted, so a copy of the table alone cannot be turned back into codes; the value is
/// prefixed <c>signup:</c> and cannot be used in <c>SignInCodes</c>) or the SHA-256 of the link secret.
/// </summary>
public sealed class SignUpTicketSecrets(
    ISignUpTicketRepository tickets,
    ISignInCodeKeys keys,
    TimeProvider timeProvider,
    IOptions<SignUpLimitsConfiguration> limits)
{
    /// <summary>The link works this long after Mailer asked for it.</summary>
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(60);

    /// <summary>Mailer may ask for the link only this long after the worker stored the ticket.</summary>
    public static readonly TimeSpan LinkIssueWindow = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Makes the code of the current code ticket of this generation, replacing an earlier one (a retry of Mailer); null when the
    /// generation is not the current, unused, unexpired code ticket. The HMAC is bound to the generation.
    /// </summary>
    public async Task<IssuedSignUpCode?> IssueCodeAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        var key = RandomNumberGenerator.GetBytes(32);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var issued = await tickets.TryIssueCodeAsync(requestId, CodeHash(key, requestId, code), keys.Protect(key), now,
            cancellationToken);
        return issued is null ? null : new IssuedSignUpCode(issued.Email, issued.Language, code);
    }

    /// <summary>
    /// Makes a new link secret for the current, unused link ticket of this generation (not older than <see cref="LinkIssueWindow"/>),
    /// replacing an earlier one: only the link of the last issue works. It ends <see cref="LinkLifetime"/> from now.
    /// </summary>
    public async Task<IssuedSignUpLink?> IssueLinkAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var issued = await tickets.TryIssueLinkAsync(requestId, LinkHash(token), now, LinkIssueWindow, LinkLifetime, cancellationToken);
        return issued is null ? null : new IssuedSignUpLink(issued.Email, issued.Language, token);
    }

    /// <summary>
    /// Counts one guess of the code of this generation and compares it in constant time. True only for the right code of a
    /// usable ticket; the ticket is used up later, in the transaction of <see cref="MailboxSignUp"/>. The same work is done when
    /// there is no usable code, so the time does not tell the cases apart.
    /// </summary>
    public async Task<bool> CheckCodeAsync(string email, Guid requestId, string code, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var secret = await tickets.TryReserveCodeAttemptAsync(email, requestId, now, limits.Value.MaxCodeAttempts, cancellationToken);
        var keyBytes = secret is null ? null : keys.Unprotect(secret.KeyProtected);
        var actual = CodeHash(keyBytes ?? RandomNumberGenerator.GetBytes(32), requestId, code);
        var expected = secret is not null && keyBytes is not null ? secret.CodeHash : new byte[actual.Length];
        return CryptographicOperations.FixedTimeEquals(actual, expected) && secret is not null && keyBytes is not null;
    }

    /// <summary>
    /// <see cref="CheckCodeAsync"/> for a person who gave only the address: counts one guess against the current code ticket of
    /// the address and compares in constant time. Returns the generation of the ticket when the code is right, else null; the
    /// same work is done without a usable ticket.
    /// </summary>
    public async Task<Guid?> CheckCodeForAddressAsync(string email, string code, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var secret = await tickets.TryReserveCodeAttemptForAddressAsync(email, now, limits.Value.MaxCodeAttempts, cancellationToken);
        var keyBytes = secret is null ? null : keys.Unprotect(secret.KeyProtected);
        var generation = secret?.RequestId ?? Guid.Empty;
        var actual = CodeHash(keyBytes ?? RandomNumberGenerator.GetBytes(32), generation, code);
        var expected = secret is not null && keyBytes is not null ? secret.CodeHash : new byte[actual.Length];
        return CryptographicOperations.FixedTimeEquals(actual, expected) && secret is not null && keyBytes is not null
            ? secret.RequestId
            : null;
    }

    internal static bool IsLinkToken(string? token) =>
        token is { Length: 43 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>The SHA-256 of the link secret as stored; the secret itself is never stored.</summary>
    public static byte[] LinkHash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static byte[] CodeHash(byte[] key, Guid requestId, string code) =>
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"signup:{requestId:N}:{code}"));
}
