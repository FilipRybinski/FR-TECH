using FluentValidation;
using Identity.Core.Resources;
using System.Net.Mail;

namespace Identity.Application.Validators;

/// <summary>
/// A plain address (<c>local@domain</c>) and nothing else. FluentValidation's <c>EmailAddress()</c> only looks for one
/// "@", so <c>Name &lt;a@b.pl&gt;</c>, a comma list or a quoted local part would pass it and later be read by a mail
/// library as display name and routing data. Every address that a mail can be sent to must pass this as well.
/// </summary>
internal static class PlainEmailAddress
{
    private static readonly char[] Forbidden = ['<', '>', '(', ')', '"', ',', ';', ':', '\\', '[', ']', ' ', '\t', '\r', '\n'];

    public static bool IsValid(string? input)
    {
        // Surrounding spaces are tolerated (the address is trimmed when it is normalized); anything inside is not.
        var value = input?.Trim();
        return IsPlain(value);
    }

    private static bool IsPlain(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.IndexOfAny(Forbidden) < 0
        && value.Count(c => c == '@') == 1
        && MailAddress.TryCreate(value, out var parsed)
        && string.IsNullOrEmpty(parsed.DisplayName)
        && string.Equals(parsed.Address, value, StringComparison.Ordinal);

    /// <summary>The address rule for every e-mail input: the usual format check plus <see cref="IsValid"/>.</summary>
    public static IRuleBuilderOptions<T, string> MustBePlainEmailAddress<T>(this IRuleBuilder<T, string> rule) =>
        rule.EmailAddress()
            .Must(IsValid)
            .WithErrorCode(ValidationCodes.InvalidEmail)
            .WithMessage(_ => IdentityMessages.InvalidEmail);
}
