using Identity.Core.Entities;

namespace Identity.Core.Repositories;

public enum SignUpTicketIssue
{
    /// <summary>The ticket was stored; it replaced the earlier generation, if any.</summary>
    Issued,

    /// <summary>The same request was already stored: a retry, nothing changed.</summary>
    Repeated,

    /// <summary>A different request for the address came inside the cooldown: the earlier ticket stays.</summary>
    TooSoon,
}

public sealed record SignUpLinkClaim(string Email, string Language, Guid RequestId);

public interface ISignUpTicketRepository
{
    Task<SignUpTicketIssue> TryIssueAsync(string email, Guid requestId, SignUpMethod method, string language,
        byte[]? codeHash, byte[]? secretHash, DateTime now, TimeSpan lifetime, TimeSpan cooldown, CancellationToken cancellationToken);

    /// <summary>
    /// Reserves one guess of the code of this generation before it is compared. Returns the stored hash, or null when the
    /// generation is not the current one, is used, expired, is not a code ticket or has no guesses left.
    /// </summary>
    Task<byte[]?> TryReserveCodeAttemptAsync(string email, Guid requestId, DateTime now, int maxAttempts,
        CancellationToken cancellationToken);

    /// <summary>Marks the ticket used (once); false when it is not the current, unused, unexpired generation.</summary>
    Task<bool> TryConsumeAsync(string email, Guid requestId, SignUpMethod method, DateTime now, CancellationToken cancellationToken);

    /// <summary>Uses a link ticket by the hash of its secret, once.</summary>
    Task<SignUpLinkClaim?> TryConsumeLinkAsync(byte[] secretHash, DateTime now, CancellationToken cancellationToken);

    Task<SignUpTicket?> GetAsync(string email, CancellationToken cancellationToken);

    /// <summary>Deletes tickets that expired before <paramref name="before"/>; returns how many.</summary>
    Task<int> DeleteStaleAsync(DateTime before, CancellationToken cancellationToken);
}
