namespace Identity.Contracts;

/// <summary>
/// Published by Identity when an account is removed for good (after the soft-delete retention, decision D3). Services that
/// keep data about the user remove it; consumers must be idempotent (the message can come twice).
/// </summary>
public sealed record UserDeleted(Guid UserId);
