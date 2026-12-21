using Identity.Application.Commands.ResetPassword;
using Identity.Application.Queries.SignIn;
using Identity.Application.Queries.SignUp;
using Identity.Application.Security;
using Identity.Application.Validators;

namespace FrTech.Identity.Tests.Unit;

public sealed class SignUpTests
{
    [Theory]
    [InlineData("pl", true)]
    [InlineData("en", true)]
    [InlineData(null, true)]
    [InlineData("de", false)]
    public void The_request_accepts_only_supported_languages(string? language, bool valid) =>
        Assert.Equal(valid, new SignUpValidator().Validate(new SignUp("anna@example.com", language)).IsValid);

    [Fact]
    public void Completion_requires_consent_and_the_displayed_version()
    {
        var request = new CompleteSignUp("test", "password1", false, "");
        var errors = new CompleteSignUpValidator().Validate(request).Errors;
        Assert.Contains(errors, error => error.ErrorCode == ValidationCodes.TermsNotAccepted);
        Assert.Contains(errors, error => error.PropertyName == nameof(CompleteSignUp.TermsVersion));
    }

    [Theory]
    [InlineData("password")]
    [InlineData("abcdefgh!")]
    public void Password_without_a_digit_is_rejected(string password) =>
        Assert.Equal(ValidationCodes.PasswordNeedsDigit, Assert.Single(new CompleteSignUpValidator()
            .Validate(new CompleteSignUp("test", password, true, "2026-12-07")).Errors).ErrorCode);

    [Theory]
    [InlineData("password", false)]
    [InlineData("password1", true)]
    public void Reset_password_needs_a_digit_too(string password, bool valid) =>
        Assert.Equal(valid, new ResetPasswordValidator().Validate(new ResetPassword("token", password)).IsValid);

    [Theory]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public void New_password_has_an_upper_limit(int length, bool valid) =>
        Assert.Equal(valid,
            new ResetPasswordValidator().Validate(new ResetPassword("token", "1" + new string('a', length - 1))).IsValid);

    [Fact]
    public void Sign_in_refuses_oversized_input()
    {
        var validator = new SignInValidator();
        Assert.True(validator.Validate(new SignIn("anna@example.com", new string('a', 200))).IsValid);
        Assert.False(validator.Validate(new SignIn(new string('a', 250) + "@x.pl", "password1")).IsValid);
        Assert.False(validator.Validate(new SignIn("anna@example.com", new string('a', 1025))).IsValid);
    }

    [Theory]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:0:1::1", "2001:db8:0:1::")]
    [InlineData("2001:db8:0:1::2", "2001:db8:0:1::")]
    [InlineData("2001:db8:0:2::1", "2001:db8:0:2::")]
    [InlineData(null, "unknown")]
    public void Network_budget_uses_ipv6_prefixes_and_normalizes_mapped_ipv4(string? address, string key) =>
        Assert.Equal(key, SignUpNetwork.Key(address));
}
