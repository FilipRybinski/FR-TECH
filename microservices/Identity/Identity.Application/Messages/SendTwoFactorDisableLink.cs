namespace Identity.Application.Messages;

/// <summary>
/// Identity's own queue message: "mail the one-time link that starts a switch-off of two-step verification" (D1). Like
/// <see cref="SendSignInCode"/> it carries only the normalized address, so the work done before the answer is the same for a
/// known and an unknown address. The link itself is made later, by Mailer, when it sends.
/// </summary>
/// <param name="Id">Id of the request: the id of the mail and of the link row, so a retry changes nothing.</param>
public sealed record SendTwoFactorDisableLink(Guid Id, string Email);
