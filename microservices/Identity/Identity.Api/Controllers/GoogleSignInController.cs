using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Identity.Application.Account;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Shared.Core.Abstractions;
using Shared.Core.Exceptions;
using Shared.Core.Policies;

namespace Identity.Api.Controllers;

[ApiController]
[Route("Identity/Google")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class GoogleSignInController(
    IOptions<GoogleLoginConfiguration> options,
    IDataProtectionProvider protection,
    IOptions<TermsConfiguration> terms,
    IHttpClientFactory clients,
    GoogleAccountSignIn accounts,
    ILogger<GoogleSignInController> logger) : ControllerBase
{
    private const string CookieName = "__Host-frtech-google";
    private const string LinkCookieName = "__Host-frtech-google-link";
    private const string UserInfoUrl = "https://openidconnect.googleapis.com/v1/userinfo";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private GoogleLoginConfiguration Settings => options.Value;
    private string CallbackUrl => Settings.PublicOrigin.TrimEnd('/') + GoogleLoginConfiguration.CallbackPath;
    private ITimeLimitedDataProtector Protector => protection.CreateProtector("Identity.GoogleSignIn.v1").ToTimeLimitedDataProtector();

    [HttpGet("Available")]
    public ActionResult<bool> Available() => Ok(Settings.Enabled);

    [HttpGet("Start")]
    public async Task<IActionResult> Start([FromQuery] bool acceptTerms = false, [FromQuery] string? termsVersion = null,
        [FromQuery] bool link = false, [FromQuery] bool reauth = false)
    {
        if (reauth)
        {
            return await StartReauthAsync();
        }

        if (!Settings.Enabled)
        {
            return LocalRedirect(LocalResult(link));
        }

        // D18: the server accepts only the Terms version the page showed.
        if (acceptTerms && !string.Equals(termsVersion, terms.Value.CurrentVersion, StringComparison.Ordinal))
        {
            return LocalRedirect("/login?terms=changed");
        }

        var userId = link ? await GetSignedInUserAsync() : null;
        if (link && userId is null)
        {
            return LocalRedirect(LocalResult(link));
        }

        return StartFlow(new GoogleFlow(RandomValue(), RandomValue(), userId, acceptTerms));
    }

    /// <summary>
    /// "Potwierdź, że to Ty" with Google (mockup c10): only for a signed-in account; the callback checks that the Google account
    /// is the connected one and leaves a proof (never a sign-in).
    /// </summary>
    private async Task<IActionResult> StartReauthAsync()
    {
        var user = Settings.Enabled ? await GetSignedInUserAsync() : null;
        return user is null
            ? LocalRedirect(ReauthResultUrl("unavailable"))
            : StartFlow(new GoogleFlow(RandomValue(), RandomValue(), null, false, user));
    }

    private RedirectResult StartFlow(GoogleFlow flow)
    {
        Response.Cookies.Append(CookieName, Protector.Protect(JsonSerializer.Serialize(flow), Lifetime), CookieSettings());
        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(flow.Verifier)));
        return Redirect(QueryHelpers.AddQueryString("https://accounts.google.com/o/oauth2/v2/auth",
            new Dictionary<string, string?>
            {
                ["client_id"] = Settings.ClientId,
                ["redirect_uri"] = CallbackUrl,
                ["response_type"] = "code",
                ["scope"] = "openid email",
                ["state"] = flow.State,
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
                ["prompt"] = "select_account",
            }));
    }

    [HttpGet("Callback")]
    public async Task<IActionResult> Callback(string? code, string? state, CancellationToken cancellationToken)
    {
        var flow = ReadFlow();
        var linking = flow?.LinkUser is not null;
        if (flow is null || !string.Equals(flow.State, state, StringComparison.Ordinal))
        {
            return LocalRedirect(LocalResult(linking));
        }

        Response.Cookies.Delete(CookieName, CookieSettings());

        if (flow.ReauthUser is { } reauthUser)
        {
            return await CompleteReauthAsync(reauthUser, code, flow.Verifier, cancellationToken);
        }

        if (!Settings.Enabled || string.IsNullOrEmpty(code) || (linking && await GetSignedInUserAsync() != flow.LinkUser))
        {
            return LocalRedirect(LocalResult(linking));
        }

        try
        {
            var profile = await GetProfileAsync(code, flow.Verifier, cancellationToken);
            var result = profile is null
                ? GoogleSignInResult.Failed
                : await accounts.CompleteAsync(profile, flow.LinkUser, flow.AcceptTerms, cancellationToken);
            if (result.Success)
            {
                return LocalRedirect(linking ? "/app/settings/security?google=linked" : "/app");
            }

            if (result.Link is { } ticket)
            {
                // The address already has an account: nothing is connected until its owner signs in the usual way.
                var value = Protector.Protect(JsonSerializer.Serialize(new LinkCookie(ticket.RequestId, ticket.Secret)), Lifetime);
                Response.Cookies.Append(LinkCookieName, value, CookieSettings(DateTimeOffset.UtcNow + Lifetime));
                return LocalRedirect("/link-google");
            }

            if (result.TwoFactorChallenge is { } challenge)
            {
                // Two-step verification (KON-R01): the challenge goes in the fragment, so it never reaches a server or a log;
                // the login page removes it from the address at once.
                return LocalRedirect("/login#challenge=" + Uri.EscapeDataString(challenge));
            }

            if (result.Reactivation is { } reactivation)
            {
                // Deactivated or being deleted (D-U8): the login page asks "Aktywuj konto?".
                return LocalRedirect("/login?reactivate=" + Uri.EscapeDataString(reactivation));
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or OperationCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Google sign-in failed while contacting Google ({ErrorType}).", exception.GetType().Name);
        }

        return LocalRedirect(LocalResult(linking));
    }

    private async Task<IActionResult> CompleteReauthAsync(Guid user, string? code, string verifier, CancellationToken cancellationToken)
    {
        if (!Settings.Enabled || string.IsNullOrEmpty(code) || await GetSignedInUserAsync() != user)
        {
            return LocalRedirect(ReauthResultUrl("failed"));
        }

        try
        {
            var profile = await GetProfileAsync(code, verifier, cancellationToken);
            if (profile is not null)
            {
                var result = await HttpContext.RequestServices.GetRequiredService<IQueryHandler<ConfirmReauthGoogle, ReauthResult>>()
                    .HandleAsync(new ConfirmReauthGoogle(user, profile.Subject), cancellationToken);
                return LocalRedirect(ReauthResultUrl(result.SecondStepRequired ? "second" : "done"));
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or OperationCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Google confirmation failed while contacting Google ({ErrorType}).", exception.GetType().Name);
        }
        catch (CustomException)
        {
            // Another Google account than the connected one.
        }

        return LocalRedirect(ReauthResultUrl("failed"));
    }

    /// <summary>
    /// Page <c>/link-google</c>: 200 <c>{ state, email?, hasPassword? }</c>, <c>state</c> = <c>ready</c>, <c>expired</c> or
    /// <c>unavailable</c> (no request in this browser, or it was used). The address is shown only to the holder of the cookie.
    /// </summary>
    [HttpGet("Link")]
    public async Task<ActionResult<GoogleLinkDto>> Link([FromServices] IQueryHandler<GetGoogleLink, GoogleLinkDto> handler,
        CancellationToken cancellationToken)
    {
        var cookie = ReadLink();
        return Ok(await handler.HandleAsync(new GetGoogleLink(cookie?.Id, cookie?.Secret), cancellationToken));
    }

    /// <summary>
    /// 204: Google connected to the signed-in account (the one that owns the address, signed in after the request, with the
    /// second step when it has one). 400 <c>GOOGLE_LINK_EXPIRED</c>, <c>GOOGLE_LINK_UNAVAILABLE</c>.
    /// </summary>
    [HttpPost("Link/Confirm")]
    [Authorize(Policy = AuthPolicies.External)]
    public async Task<IActionResult> ConfirmLink([FromServices] ICommandHandler<ConfirmGoogleLink> handler,
        CancellationToken cancellationToken)
    {
        var cookie = ReadLink();
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                                ?? throw new InvalidOperationException("Missing user id claim."));
        await handler.HandleAsync(new ConfirmGoogleLink(userId, cookie?.Id, cookie?.Secret), cancellationToken);
        Response.Cookies.Delete(LinkCookieName, CookieSettings());
        return NoContent();
    }

    /// <summary>"Nie teraz" (or leaving): 204, the request is used up and the cookie removed.</summary>
    [HttpPost("Link/Decline")]
    public async Task<IActionResult> DeclineLink([FromServices] ICommandHandler<DeclineGoogleLink> handler,
        CancellationToken cancellationToken)
    {
        var cookie = ReadLink();
        await handler.HandleAsync(new DeclineGoogleLink(cookie?.Id, cookie?.Secret), cancellationToken);
        Response.Cookies.Delete(LinkCookieName, CookieSettings());
        return NoContent();
    }

    private async Task<GoogleProfile?> GetProfileAsync(string code, string verifier, CancellationToken cancellationToken)
    {
        var client = clients.CreateClient("GoogleSignIn");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = Settings.ClientId,
            ["client_secret"] = Settings.ClientSecret,
            ["redirect_uri"] = CallbackUrl,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = verifier,
        });
        using var response = await client.PostAsync("https://oauth2.googleapis.com/token", form, cancellationToken);
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken);
        if (string.IsNullOrEmpty(token?.AccessToken))
        {
            return null;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, UserInfoUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        using var userInfo = await client.SendAsync(request, cancellationToken);
        userInfo.EnsureSuccessStatusCode();
        var profile = await userInfo.Content.ReadFromJsonAsync<UserInfoResponse>(cancellationToken);
        // Google is authoritative for Gmail and Workspace addresses. Third-party addresses may have changed owners.
        return profile is { Verified: true, Subject: { Length: > 0 } subject, Email: { Length: > 0 } email }
            && (email.EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(profile.HostedDomain))
            ? new GoogleProfile(subject, email)
            : null;
    }

    private GoogleFlow? ReadFlow()
    {
        if (!Request.Cookies.TryGetValue(CookieName, out var cookie))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<GoogleFlow>(Protector.Unprotect(cookie));
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException)
        {
            return null;
        }
    }

    private LinkCookie? ReadLink()
    {
        if (!Request.Cookies.TryGetValue(LinkCookieName, out var cookie))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<LinkCookie>(Protector.Unprotect(cookie));
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException)
        {
            return null;
        }
    }

    private async Task<Guid?> GetSignedInUserAsync()
    {
        var result = await HttpContext.AuthenticateAsync(AuthPolicies.External);
        return result.Succeeded && Guid.TryParse(result.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id : null;
    }

    private static CookieOptions CookieSettings(DateTimeOffset? expires = null) => new()
    {
        Expires = expires,
        Path = "/",
        Secure = true,
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
    };

    private static string RandomValue() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    private static string ReauthResultUrl(string result) => "/app/settings/security?reauth=" + result;

    private static string LocalResult(bool linking) => linking ? "/app/settings/security?google=failed" : "/google-failed";

    private sealed record LinkCookie(Guid Id, string Secret);
    private sealed record GoogleFlow(string State, string Verifier, Guid? LinkUser, bool AcceptTerms, Guid? ReauthUser = null);
    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken);
    private sealed record UserInfoResponse(
        [property: JsonPropertyName("sub")] string? Subject,
        [property: JsonPropertyName("email")] string? Email,
        [property: JsonPropertyName("email_verified")] bool Verified,
        [property: JsonPropertyName("hd")] string? HostedDomain);
}
