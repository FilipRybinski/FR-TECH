using System.Security.Cryptography;
using Identity.Core.Configuration;
using Identity.Core.Repositories;
using Microsoft.Extensions.Options;

namespace Identity.Application.Security;

public enum CodeCheckKind
{
    /// <summary>No right code (wrong, missing, used, expired, no guesses left).</summary>
    None,

    /// <summary>The right code of a confirmed account; not yet used up.</summary>
    Account,

    /// <summary>The right code of the registration ticket of the address; <see cref="CodeCheck.RequestId"/> is its generation.</summary>
    Ticket,
}

public sealed record CodeCheck(CodeCheckKind Kind, Guid RequestId)
{
    public static readonly CodeCheck Nothing = new(CodeCheckKind.None, Guid.Empty);
}

/// <summary>
/// The guess of a code while registration by code is on. Every address, whatever its state, goes through ONE statement with
/// the same text and then ONE constant-time comparison (account code or ticket code, never both). A confirmed account
/// passes its Id, stamp and an empty ticket address; an address without a confirmed account passes empty Id and stamp
/// and the ticket address, so a leftover ticket of an account is never counted and the code of an account is never read for
/// a ticket.
/// </summary>
public sealed class SignInCodeCheck(
    ISignUpTicketRepository tickets,
    ISignInCodeKeys keys,
    TimeProvider timeProvider,
    IOptions<SignInCodeConfiguration> options,
    IOptions<SignUpLimitsConfiguration> limits)
{
    public async Task<CodeCheck> CheckAsync(Guid? confirmedUserId, Guid accessStamp, string email, string code,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var userId = confirmedUserId ?? Guid.Empty;
        var secret = await tickets.TryReserveCombinedCodeAttemptAsync(userId, confirmedUserId is null ? Guid.Empty : accessStamp,
            confirmedUserId is null ? email : string.Empty, now, options.Value.MaxAttempts, limits.Value.MaxCodeAttempts,
            cancellationToken);

        var keyBytes = secret is null ? null : keys.Unprotect(secret.KeyProtected);
        var key = keyBytes ?? RandomNumberGenerator.GetBytes(32);
        var isTicket = secret is { Source: "ticket" };
        var actual = isTicket ? SignUpTicketSecrets.CodeHash(key, secret!.RequestId, code) : EmailSignInCodes.Hash(key, userId, code);
        var expected = secret is not null && keyBytes is not null ? secret.CodeHash : new byte[actual.Length];
        var match = CryptographicOperations.FixedTimeEquals(actual, expected) && secret is not null && keyBytes is not null;
        if (!match)
        {
            return CodeCheck.Nothing;
        }

        return new CodeCheck(isTicket ? CodeCheckKind.Ticket : CodeCheckKind.Account, secret!.RequestId);
    }
}
