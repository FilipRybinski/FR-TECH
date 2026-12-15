using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignUp;

/// <summary>Asks for a registration e-mail without changing any account.</summary>
public sealed record SignUp(string Email, string? Language = null) : ICommand;

/// <summary>Activates the mailbox proved by this link and sets the password and terms in one transaction.</summary>
public sealed record CompleteSignUp(string Token, string Password, bool AcceptTerms, string TermsVersion, string? Language = null) : ICommand
{
    public override string ToString() => nameof(CompleteSignUp);
}
