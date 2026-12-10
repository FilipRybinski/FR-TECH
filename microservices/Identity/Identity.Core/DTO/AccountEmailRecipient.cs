namespace Identity.Core.DTO;

/// <summary>What an account e-mail needs to know about its recipient.</summary>
/// <param name="Language">Preferred e-mail language: <c>pl</c> or <c>en</c>.</param>
/// <param name="PendingEmail">New address waiting for confirmation (D-U3); the e-mail change link goes there.</param>
public sealed record AccountEmailRecipient(Guid Id, string Email, string Name, string Language, bool IsEmailConfirmed,
    string? PendingEmail = null);
