namespace Identity.Core.Configuration;

public sealed class GoogleLoginConfiguration
{
    public const string CallbackPath = "/Identity/Google/Callback";

    public const string GoogleAuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string GoogleTokenEndpoint = "https://oauth2.googleapis.com/token";
    public const string GoogleUserInfoEndpoint = "https://openidconnect.googleapis.com/v1/userinfo";

    /// <summary>The only hosts, besides Google, that an endpoint may point to, and only in <c>Development</c>: the local test provider (docs/ARCHITECTURE.md § 3.2 D-U6).</summary>
    private static readonly string[] LocalProviderHosts = ["localhost", "google-test"];

    public bool Enabled { get; set; }
    public string PublicOrigin { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";

    /// <summary>Where the browser is sent to choose a Google account. Google by default.</summary>
    public string AuthorizationEndpoint { get; set; } = GoogleAuthorizationEndpoint;

    /// <summary>Where the server exchanges the code. Google by default.</summary>
    public string TokenEndpoint { get; set; } = GoogleTokenEndpoint;

    /// <summary>Where the server reads the profile. Google by default.</summary>
    public string UserInfoEndpoint { get; set; } = GoogleUserInfoEndpoint;

    /// <summary>
    /// Checked when the service starts: an endpoint other than Google's is allowed only in <c>Development</c> and only on
    /// <c>localhost</c> or the compose service <c>google-test</c>, so a stub can never receive a production sign-in.
    /// </summary>
    public bool HasAllowedEndpoints(bool development) =>
        IsAllowed(AuthorizationEndpoint, GoogleAuthorizationEndpoint, development)
        && IsAllowed(TokenEndpoint, GoogleTokenEndpoint, development)
        && IsAllowed(UserInfoEndpoint, GoogleUserInfoEndpoint, development);

    private static bool IsAllowed(string value, string google, bool development) =>
        string.Equals(value, google, StringComparison.Ordinal)
        || (development && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" && string.IsNullOrEmpty(uri.UserInfo)
            && LocalProviderHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase));
}
