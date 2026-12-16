using Identity.Core.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;

namespace Identity.Application.Services;

/// <summary>
/// Startup check of the two links of the "new sign-in" e-mail, <see cref="AccountLinksConfiguration.SessionsUrl"/> and
/// <see cref="AccountLinksConfiguration.ForgotPasswordUrl"/>. The e-mail must always carry working links, and a wrong
/// value in the settings must not turn a security notice into a way to send people elsewhere, so a missing or
/// unexpected value stops the service at startup instead of sending alerts with it (or losing them in the Mailer's
/// retries). Both links must:
/// <list type="bullet">
/// <item>be absolute, without credentials, a query or a fragment, over https (http only on a loopback host);</item>
/// <item>live on the address of the app itself, which is the origin of <see cref="AccountLinksConfiguration.ResetPasswordUrl"/>
/// (the link that already carries the password reset token);</item>
/// <item>point at the page the frontend serves for them: <see cref="SessionsPath"/> and <see cref="ForgotPasswordPath"/>.</item>
/// </list>
/// Sign-in and registration links follow the same origin and path checks, with HTTPS required in Production.
/// </summary>
public sealed class AccountLinksValidator(IHostEnvironment? environment = null) : IValidateOptions<AccountLinksConfiguration>
{
    /// <summary>The settings page that lists the sessions (frontend route).</summary>
    public const string SessionsPath = "/app/settings/security";

    /// <summary>The page that starts a password reset (frontend route).</summary>
    public const string ForgotPasswordPath = "/forgot-password";

    public const string CompleteSignUpPath = "/complete-sign-up";
    public const string SignInPath = "/login";
    public const string DisableTwoFactorPath = "/disable-two-factor";
    public const string NotMePath = "/not-me";

    public ValidateOptionsResult Validate(string? name, AccountLinksConfiguration options)
    {
        if (Check(nameof(AccountLinksConfiguration.ResetPasswordUrl), options.ResetPasswordUrl, out var app, appOrigin: null, path: null)
            is { } appError)
        {
            return appError;
        }

        return Check(nameof(AccountLinksConfiguration.SessionsUrl), options.SessionsUrl, out _, app, SessionsPath)
            ?? Check(nameof(AccountLinksConfiguration.ForgotPasswordUrl), options.ForgotPasswordUrl, out _, app, ForgotPasswordPath)
            ?? Check(nameof(AccountLinksConfiguration.CompleteSignUpUrl), options.CompleteSignUpUrl, out _, app, CompleteSignUpPath,
                allowLocalHttp: environment?.IsProduction() == false)
            ?? Check(nameof(AccountLinksConfiguration.SignInUrl), options.SignInUrl, out _, app, SignInPath,
                allowLocalHttp: environment?.IsProduction() == false)
            ?? CheckOptional(nameof(AccountLinksConfiguration.DisableTwoFactorUrl), options.DisableTwoFactorUrl, app, DisableTwoFactorPath)
            ?? CheckOptional(nameof(AccountLinksConfiguration.NotMeUrl), options.NotMeUrl, app, NotMePath)
            ?? ValidateOptionsResult.Success;
    }

    /// <summary>The D1 links are optional while the feature is off: an empty value passes, a set one is checked like the others.</summary>
    private ValidateOptionsResult? CheckOptional(string key, string? url, Uri? app, string path) =>
        string.IsNullOrWhiteSpace(url) ? null : Check(key, url, out _, app, path, allowLocalHttp: environment?.IsProduction() == false);

    /// <summary>The error of a value, or null when it is fine. <paramref name="uri"/> is the parsed value.</summary>
    private static ValidateOptionsResult? Check(string key, string? url, out Uri? uri, Uri? appOrigin, string? path, bool allowLocalHttp = true)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url))
        {
            return Fail(key, "is required");
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || string.IsNullOrEmpty(parsed.Host))
        {
            return Fail(key, "must be an absolute URL");
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            return Fail(key, "must not contain credentials");
        }

        // Plain http only for a local frontend (ng serve); anywhere else the link would travel unprotected.
        if (!(parsed.Scheme == Uri.UriSchemeHttps || (allowLocalHttp && parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback)))
        {
            return Fail(key, allowLocalHttp ? "must use https (http only on localhost)" : "must use https");
        }

        uri = parsed;
        if (path is null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(parsed.Query) || !string.IsNullOrEmpty(parsed.Fragment))
        {
            return Fail(key, "must not have a query or a fragment");
        }

        if (appOrigin is not null && parsed.GetLeftPart(UriPartial.Authority) != appOrigin.GetLeftPart(UriPartial.Authority))
        {
            return Fail(key, $"must be on the address of the app ({appOrigin.GetLeftPart(UriPartial.Authority)}, from ResetPasswordUrl)");
        }

        return parsed.AbsolutePath == path ? null : Fail(key, $"must point at {path}");
    }

    private static ValidateOptionsResult Fail(string key, string reason) =>
        ValidateOptionsResult.Fail($"{nameof(AccountLinksConfiguration)}:{key} {reason}.");
}
