using System.Security.Cryptography;
using System.Text;
using Identity.Core.Configuration;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

/// <summary>
/// One-time six-digit sign-in codes (docs/ARCHITECTURE.md § 3.2 D-U11). A code is made when Mailer asks for it, right
/// before it sends the e-mail, and is returned only to that caller; the database keeps an HMAC of it. A code belongs to
/// one state of the account, its access stamp: every statement that stores, counts or uses a code checks that the account
/// still has that stamp (it changes with the address, the password, a block, a deletion, a role), so a change of the
/// account kills the codes made before it. Guesses are counted in the statement that reads the code, and the right code
/// is consumed with a conditional update, so parallel use of one code lets exactly one caller through.
/// </summary>
public sealed class EmailSignInCodes(
    IEmailSignInCodeRepository codes,
    ISignInCodeKeys keys,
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
    /// Makes a code for a pending request and replaces the previous code. The request supplies the deadline.
    /// </summary>
    public async Task<string?> IssueAsync(Guid userId, Guid accessStamp, Guid requestId,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        var key = RandomNumberGenerator.GetBytes(32);
        var stored = await codes.TryIssueAsync(userId, accessStamp, requestId, Hash(key, userId, code),
            keys.Protect(key), now, options.Value, cancellationToken);
        return stored ? code : null;
    }

    /// <summary>
    /// True when <paramref name="code"/> is the usable code of the account, which must still be in the state
    /// <paramref name="accessStamp"/> the caller read it in; the code is then used up. Every call counts as a guess; for an account without a usable code the same work is done, so the time does not tell the cases apart.
    /// </summary>
    public async Task<bool> TryUseAsync(Guid userId, Guid accessStamp, string code, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var secret = await codes.RegisterAttemptAsync(userId, accessStamp, now, options.Value.MaxAttempts, cancellationToken);
        var keyBytes = secret is null ? null : keys.Unprotect(secret.KeyProtected);

        // Without a usable code the hash is still computed (with a throw-away key) and compared.
        var actual = Hash(keyBytes ?? RandomNumberGenerator.GetBytes(32), userId, code);
        var expected = secret is not null && keyBytes is not null ? secret.CodeHash : new byte[actual.Length];
        var match = CryptographicOperations.FixedTimeEquals(actual, expected) && secret is not null && keyBytes is not null;
        return match && await codes.ConsumeAsync(userId, accessStamp, secret!.RequestId, now, cancellationToken);
    }

    /// <summary>Uses up the code a guess just matched (the conditional update; one caller wins).</summary>
    public Task<bool> ConsumeAsync(Guid userId, Guid accessStamp, Guid requestId, CancellationToken cancellationToken) =>
        codes.ConsumeAsync(userId, accessStamp, requestId, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);

    internal static byte[] Hash(byte[] key, Guid userId, string code) =>
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{userId:N}:{code}"));
}
