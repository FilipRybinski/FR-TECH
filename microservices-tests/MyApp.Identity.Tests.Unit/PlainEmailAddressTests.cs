using Identity.Application.Account;
using Identity.Application.Commands.ForgotPassword;
using Identity.Application.Commands.ResendConfirmationEmail;
using Identity.Application.Queries.SignIn;
using Identity.Application.Validators;

namespace MyApp.Identity.Tests.Unit;

/// <summary>Only a plain <c>local@domain</c> address may reach a mail: "Name &lt;a@b&gt;" and lists bypass the sending limits.</summary>
public class PlainEmailAddressTests
{
    [Theory]
    [InlineData("anna@example.com", true)]
    [InlineData("anna.k+tag@sub.example.co.uk", true)]
    [InlineData("Anna <anna@example.com>", false)]
    [InlineData("<anna@example.com>", false)]
    [InlineData("anna@example.com, evil@example.org", false)]
    [InlineData("anna@example.com;evil@example.org", false)]
    [InlineData("\"anna@example.com\"@example.org", false)]
    [InlineData("anna@example.com (Anna)", false)]
    [InlineData("anna@@example.com", false)]
    [InlineData("anna@example.com\r\nBcc: evil@example.org", false)]
    [InlineData("anna example@example.com", false)]
    [InlineData("anna", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_plain_address_is_accepted(string? value, bool expected) =>
        Assert.Equal(expected, PlainEmailAddress.IsValid(value));

    [Fact]
    public void Every_input_that_can_cause_a_mail_refuses_a_name_and_address_form()
    {
        const string tricky = "Anna <anna@example.com>";

        Assert.False(new RequestEmailCodeValidator().Validate(new RequestEmailCode(tricky)).IsValid);
        Assert.False(new ForgotPasswordValidator().Validate(new ForgotPassword(tricky)).IsValid);
        Assert.False(new ResendConfirmationEmailValidator().Validate(new ResendConfirmationEmail(tricky)).IsValid);
        Assert.False(new RequestEmailChangeRequestValidator().Validate(new RequestEmailChangeRequest(tricky, "password")).IsValid);
    }
}
