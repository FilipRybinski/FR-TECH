using Identity.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Identity.Application.Services;

/// <summary>
/// With the D1 flag on, the two pages of its mails must be set: otherwise the mailbox link and the "To nie ja" link would
/// silently not go out. The service does not start; with the flag off both may stay empty (their form is checked by
/// <see cref="AccountLinksValidator"/>).
/// </summary>
public sealed class TwoFactorDisableLinksValidator(IOptions<TwoFactorDisableConfiguration> disable) : IValidateOptions<AccountLinksConfiguration>
{
    public ValidateOptionsResult Validate(string? name, AccountLinksConfiguration options)
    {
        if (!disable.Value.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        if (string.IsNullOrWhiteSpace(options.DisableTwoFactorUrl))
        {
            return ValidateOptionsResult.Fail($"{nameof(AccountLinksConfiguration)}:{nameof(AccountLinksConfiguration.DisableTwoFactorUrl)} is required while TwoFactorDisableConfiguration:Enabled is true.");
        }

        return string.IsNullOrWhiteSpace(options.NotMeUrl)
            ? ValidateOptionsResult.Fail($"{nameof(AccountLinksConfiguration)}:{nameof(AccountLinksConfiguration.NotMeUrl)} is required while TwoFactorDisableConfiguration:Enabled is true.")
            : ValidateOptionsResult.Success;
    }
}
