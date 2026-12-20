using System.ComponentModel.DataAnnotations;
namespace Identity.Core.DTO;

/// <summary>A request to switch two-step verification off that is waiting for its deadline (D1).</summary>
/// <param name="Mode"><c>trusted</c> (password and a trusted browser: short delay) or <c>untrusted</c> (long delay).</param>
/// <param name="RequestedAt">UTC; when the request was made.</param>
/// <param name="DeadlineAt">UTC; computed by the server, never changes: two-step verification is switched off then.</param>
public sealed record TwoFactorDisablePendingDto(
    Guid Id,
    [property: AllowedValues(TwoFactorDisablePendingDto.Trusted, TwoFactorDisablePendingDto.Untrusted)] string Mode,
    DateTime RequestedAt,
    DateTime DeadlineAt)
{
    public const string Trusted = "trusted";
    public const string Untrusted = "untrusted";
}

/// <summary>Answer of <c>GET Identity/TwoFactor/DisableRequest</c>: the banner state; <paramref name="Pending"/> is null when nothing waits.</summary>
/// <param name="MaskedEmail">Only after the request of the mailbox link: the account address as "a•••@host", for the confirmation screen.</param>
public sealed record TwoFactorDisableStatusDto(TwoFactorDisablePendingDto? Pending, string? MaskedEmail = null);
