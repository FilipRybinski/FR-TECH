using System.Security.Cryptography;
using System.Text;
using Identity.Core.Configuration;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

/// <summary>
/// One-time six-digit sign-in codes (docs/ARCHITECTURE.md § 3.2 D-U11). A code is made when the queued request is handled
/// and is only ever returned to the caller that mails it; the database keeps an HMAC of it. Guesses are counted in the
/// statement that reads the code, and the right code is consumed with a conditional update, so parallel use of one
/// code lets exactly one caller through.
/// </summary>
public sealed class EmailSignInCodes(
    IEmailSignInCodeRepository codes,
    ISecretProtector protector,
    TimeProvider timeProvider,
    IOptions<SignInCodeConfiguration> options)
{
    public const int Length = 6;

    /// <summary>Strips the spaces and dashes people paste ("123 456", "123-456"); null when it is not six digits.</summary>
    public static string? Normalize(string? input)
    {
        if (input is null)
        {
            return null;
        }

        var digits = new string(input.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        return digits.Length == Length && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    /// <summary>
    /// Makes a code for the account, valid until <paramref name="expiresAt"/>, and stores it replacing the previous one.
    /// Null when the cooldown or the hourly limit of the account holds it back; then nothing was stored.
    /// </summary>
    public async Task<string?> IssueAsync(Guid userId, Guid requestId, DateTime expiresAt, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        var key = RandomNumberGenerator.GetBytes(32);
        var stored = await codes.TryIssueAsync(userId, requestId, Hash(key, userId, code),
            protector.Protect(Convert.ToBase64String(key)), now, expiresAt, options.Value, cancellationToken);
        return stored ? code : null;
    }

    /// <summary>
    /// True when <paramref name="code"/> is the usable code of the account; it is then used up. Every call counts as a
    /// guess; for an account without a usable code the same work is done, so the time does not tell the cases apart.
    /// </summary>
    public async Task<bool> TryUseAsync(Guid userId, string code, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var secret = await codes.RegisterAttemptAsync(userId, now, options.Value.MaxAttempts, cancellationToken);
        var key = secret is null ? null : protector.Unprotect(secret.KeyProtected);
        byte[]? keyBytes = null;
        if (key is not null)
        {
            try
            {
                keyBytes = Convert.FromBase64String(key);
            }
            catch (FormatException)
            {
            }
        }

        // Without a usable code the hash is still computed (with a throw-away key) and compared.
        var actual = Hash(keyBytes ?? RandomNumberGenerator.GetBytes(32), userId, code);
        var expected = secret is not null && keyBytes is not null ? secret.CodeHash : new byte[actual.Length];
        var match = CryptographicOperations.FixedTimeEquals(actual, expected) && secret is not null && keyBytes is not null;
        return match && await codes.ConsumeAsync(userId, secret!.RequestId, now, cancellationToken);
    }

    private static byte[] Hash(byte[] key, Guid userId, string code) =>
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{userId:N}:{code}"));
}
