using Shared.Core.Abstractions;

namespace Identity.Application.Commands.ResetPassword;

/// <summary>
/// Sets a new password with the token from the reset link. An account with two-step verification also needs
/// <paramref name="Code"/>, a code from the app or a recovery code (KON-R02); without it nothing changes.
/// </summary>
public sealed record ResetPassword(string Token, string Password, string? Code = null) : ICommand;
