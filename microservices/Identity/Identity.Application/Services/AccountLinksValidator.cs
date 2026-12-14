using Identity.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Identity.Application.Services;

/// <summary>
/// Startup check of <see cref="AccountLinksConfiguration.SessionsUrl"/>: the "new sign-in" e-mail must always carry a
/// working link, so a missing or malformed value stops the service at startup instead of sending alerts without one
/// (or losing them in the Mailer's retries). The older links keep their lenient behaviour.
/// </summary>
public sealed class AccountLinksValidator : IValidateOptions<AccountLinksConfiguration>
{
    public ValidateOptionsResult Validate(string? name, AccountLinksConfiguration options)
    {
        var url = options.SessionsUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            return Fail("is required");
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return Fail("must be an absolute URL");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return Fail("must not contain credentials");
        }

        // Plain http only for a local frontend (ng serve); anywhere else the link would travel unprotected.
        var allowed = uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
        return allowed ? ValidateOptionsResult.Success : Fail("must use https (http only on localhost)");
    }

    private static ValidateOptionsResult Fail(string reason) =>
        ValidateOptionsResult.Fail($"{nameof(AccountLinksConfiguration)}:{nameof(AccountLinksConfiguration.SessionsUrl)} {reason}.");
}
