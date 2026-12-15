namespace Shared.Core.Policies;

public static class AuthPolicies
{
    public const string External = "ExternalPolicy";
    public const string Internal = "InternalPolicy";

    /// <summary>Signed-in user (session cookie) with the <see cref="AdministratorRole"/> role.</summary>
    public const string Admin = "AdminPolicy";

    /// <summary>
    /// Authentication scheme for the session cookie that does not reject tokens made stale by an access change.
    /// Only Identity's <c>IsAuthorized</c> uses it, to exchange a stale token for a fresh one (or answer 403 when blocked).
    /// </summary>
    public const string ExternalSession = "ExternalSessionScheme";

    /// <summary>
    /// Claim that only service-to-service tokens carry (<c>token_use: internal</c>). The <see cref="Internal"/> policy requires
    /// it, so a user's session token is never accepted as an internal one, even with a misconfigured shared signing key.
    /// </summary>
    public const string TokenUseClaim = "token_use";

    public const string InternalTokenUse = "internal";

    /// <summary>
    /// Policy of the one gRPC call that hands out a sign-in code (Identity's <c>SignInCodeIssuerRpc</c>). It accepts only a
    /// token signed with the key of <c>SignInCodeIssuerAuthorizationConfiguration</c>, which only Mailer and Identity hold; the
    /// general <see cref="Internal"/> token of every other service is refused there, and this token is refused everywhere else.
    /// </summary>
    public const string SignInCodeIssuer = "SignInCodeIssuerPolicy";

    /// <summary>Value of the <see cref="TokenUseClaim"/> of a token for <see cref="SignInCodeIssuer"/>.</summary>
    public const string SignInCodeIssuerTokenUse = "sign-in-code-issuer";

    /// <summary>Role name as Identity puts it in the session token.</summary>
    public const string AdministratorRole = "Administrator";
}
