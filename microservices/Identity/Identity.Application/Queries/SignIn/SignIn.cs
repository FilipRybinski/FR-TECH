using Identity.Core.DTO;
using Shared.Core.Abstractions;

namespace Identity.Application.Queries.SignIn;

/// <param name="RememberMe">"Zapamiętaj mnie": stay signed in for 30 days (persistent cookie) instead of until the browser closes.</param>
public record SignIn(string Email, string Password, bool RememberMe = false) : IQuery<SignInOutcome>;
