using Identity.Api.Controllers;
using Identity.Core.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FrTech.Identity.Tests.Unit;

/// <summary>D18: the Google start accepts the Terms only in the version the page showed.</summary>
public sealed class GoogleStartTermsTests
{
    private static GoogleSignInController Create() => new(
        Options.Create(new GoogleLoginConfiguration { Enabled = true, PublicOrigin = "https://app.example", ClientId = "id" }),
        new EphemeralDataProtectionProvider(),
        Options.Create(new TermsConfiguration { CurrentVersion = "2026-12-07" }),
        null!,
        null!,
        NullLogger<GoogleSignInController>.Instance)
    {
        ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() },
    };

    [Theory]
    [InlineData(null)]
    [InlineData("2026-12-05")]
    public async Task Start_WithOldOrMissingTermsVersion_RedirectsBackWithoutGoogle(string? version)
    {
        var result = await Create().Start(acceptTerms: true, termsVersion: version);

        var redirect = Assert.IsType<LocalRedirectResult>(result);
        Assert.Equal("/login?terms=changed", redirect.Url);
    }

    [Fact]
    public async Task Start_WithCurrentTermsVersion_GoesToGoogle()
    {
        var result = await Create().Start(acceptTerms: true, termsVersion: "2026-12-07");

        var redirect = Assert.IsType<RedirectResult>(result);
        Assert.StartsWith("https://accounts.google.com/", redirect.Url, StringComparison.Ordinal);
    }
}
