namespace Identity.Core.DTO;

/// <summary>The public contact of the administrator; <c>Email</c> is null while none is configured.</summary>
public sealed record AdminContactDto(string? Email);
