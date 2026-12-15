using System.Runtime.CompilerServices;
using Mailer.Contracts;
using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.Mailbox.Handlers;
using Mailer.Infrastructure.Mailbox.Rendering;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace MyApp.Mailer.Tests.Unit;

/// <summary>
/// The "Dokończ rejestrację" mail (SignUpLink), compared with golden files, and the pages the "account exists" notice accepts.
/// Identity issues the real link at delivery (commit 7); the test link below is a fixture, not a token. Update the files
/// with <c>UPDATE_GOLDEN=1</c> and review the diff.
/// </summary>
public class RegistrationTemplateTests
{
    private static readonly Uri FixtureLink = new("https://fr-tech.pl/complete-sign-up#token=fixture-not-a-real-token");

    private static HandlebarsEmailTemplateRenderer Renderer() =>
        new(Options.Create(new EmailBrandingConfiguration { AppUrl = "https://fr-tech.pl" }),
            new FakeTimeProvider(AccountNoticeGoldenTests.Clock));

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void The_complete_sign_up_mail_is_the_one_recorded_in_the_golden_file(string language)
    {
        var mail = RegistrationEmailTemplates.RenderSignUpLink(Renderer(), EmailLanguages.Parse(language), FixtureLink);
        var actual = $"Subject: {mail.Subject}\n===== HTML =====\n{mail.Html}\n===== TEXT =====\n{mail.Text.TrimEnd()}\n";

        var path = Path.Combine(TestDirectory(), "Golden", "AccountNotice", $"SignUpLink.{language}.golden");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            File.WriteAllText(path, actual, new System.Text.UTF8Encoding(false));
        }

        Assert.True(File.Exists(path), $"Golden file missing: {path}");
        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n"), actual.Replace("\r\n", "\n"));
        Assert.Contains(FixtureLink.AbsoluteUri, mail.Html);
        Assert.Contains(FixtureLink.AbsoluteUri, mail.Text);
    }

    [Theory]
    [InlineData("https://fr-tech.pl/login?token=abc", "https://fr-tech.pl/forgot-password")]
    [InlineData("https://fr-tech.pl/login#token=abc", "https://fr-tech.pl/forgot-password")]
    [InlineData("https://fr-tech.pl/login", "https://fr-tech.pl/forgot-password?x=1")]
    [InlineData("https://user:pass@fr-tech.pl/login", "https://fr-tech.pl/forgot-password")]
    [InlineData("http://fr-tech.pl/login", "https://fr-tech.pl/forgot-password")]
    [InlineData(null, "https://fr-tech.pl/forgot-password")]
    public void The_account_exists_notice_refuses_links_that_could_carry_a_secret(string? signIn, string? reset) =>
        Assert.Throws<InvalidOperationException>(() =>
            RegistrationEmailTemplates.RenderAccountExists(Renderer(), EmailLanguage.Pl, signIn, reset));

    private static string TestDirectory([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
}
