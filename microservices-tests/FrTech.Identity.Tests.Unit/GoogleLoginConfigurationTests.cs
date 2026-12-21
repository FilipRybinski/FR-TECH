using Identity.Api.Controllers;
using Identity.Core.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FrTech.Identity.Tests.Unit;

/// <summary>K2: the endpoints of the Google sign-in are configurable for the local test provider, and only there.</summary>
public sealed class GoogleLoginConfigurationTests
{
    private static GoogleLoginConfiguration Stub() => new()
    {
        AuthorizationEndpoint = "http://localhost:8090/authorize",
        TokenEndpoint = "http://google-test:8090/token",
        UserInfoEndpoint = "http://google-test:8090/userinfo",
    };

    [Fact]
    public void The_defaults_are_the_google_addresses_in_every_environment()
    {
        var settings = new GoogleLoginConfiguration();

        Assert.Equal("https://accounts.google.com/o/oauth2/v2/auth", settings.AuthorizationEndpoint);
        Assert.Equal("https://oauth2.googleapis.com/token", settings.TokenEndpoint);
        Assert.Equal("https://openidconnect.googleapis.com/v1/userinfo", settings.UserInfoEndpoint);
        Assert.True(settings.HasAllowedEndpoints(development: false));
        Assert.True(settings.HasAllowedEndpoints(development: true));
    }

    [Fact]
    public void A_production_section_without_endpoints_binds_to_the_google_addresses()
    {
        var section = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GoogleLoginConfiguration:Enabled"] = "true",
            ["GoogleLoginConfiguration:PublicOrigin"] = "https://app.example",
            ["GoogleLoginConfiguration:ClientId"] = "id",
            ["GoogleLoginConfiguration:ClientSecret"] = "secret",
        }).Build().GetSection(nameof(GoogleLoginConfiguration));

        var settings = section.Get<GoogleLoginConfiguration>()!;

        Assert.Equal(GoogleLoginConfiguration.GoogleAuthorizationEndpoint, settings.AuthorizationEndpoint);
        Assert.Equal(GoogleLoginConfiguration.GoogleTokenEndpoint, settings.TokenEndpoint);
        Assert.Equal(GoogleLoginConfiguration.GoogleUserInfoEndpoint, settings.UserInfoEndpoint);
        Assert.True(settings.HasAllowedEndpoints(development: false));
    }

    [Fact]
    public void The_local_test_provider_is_allowed_only_in_development()
    {
        Assert.True(Stub().HasAllowedEndpoints(development: true));
        Assert.False(Stub().HasAllowedEndpoints(development: false));
    }

    [Theory]
    [InlineData("https://evil.example/authorize")]
    [InlineData("http://localhost.evil.example/authorize")]
    [InlineData("http://user@localhost:8090/authorize")]
    [InlineData("ftp://localhost/authorize")]
    [InlineData("/authorize")]
    [InlineData("")]
    public void Any_other_host_is_refused_even_in_development(string endpoint)
    {
        Assert.False(new GoogleLoginConfiguration { AuthorizationEndpoint = endpoint }.HasAllowedEndpoints(development: true));
        Assert.False(new GoogleLoginConfiguration { TokenEndpoint = endpoint }.HasAllowedEndpoints(development: true));
        Assert.False(new GoogleLoginConfiguration { UserInfoEndpoint = endpoint }.HasAllowedEndpoints(development: true));
    }

    [Fact]
    public async Task The_start_redirects_to_the_configured_authorization_endpoint()
    {
        var settings = Stub();
        settings.Enabled = true;
        settings.PublicOrigin = "http://localhost:8080";
        settings.ClientId = "id";
        var controller = new GoogleSignInController(Options.Create(settings), new EphemeralDataProtectionProvider(),
            Options.Create(new TermsConfiguration()), null!, null!, NullLogger<GoogleSignInController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() },
        };

        var redirect = Assert.IsType<RedirectResult>(await controller.Start());

        Assert.StartsWith("http://localhost:8090/authorize?", redirect.Url, StringComparison.Ordinal);
        Assert.Contains("code_challenge_method=S256", redirect.Url, StringComparison.Ordinal);
    }
}
