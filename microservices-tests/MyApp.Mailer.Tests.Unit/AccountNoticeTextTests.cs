using Mailer.Contracts;
using Mailer.Infrastructure.Mailbox.Rendering;
using Mailer.Infrastructure.Mailbox.Resources;

namespace MyApp.Mailer.Tests.Unit;

/// <summary>
/// The texts of the account notices live in resource files: both languages must hold the same keys with real text, a
/// missing key must stop the e-mail (never an empty or half-English one), and what a person writes must be encoded.
/// </summary>
public class AccountNoticeTextTests
{
    [Fact]
    public void Polish_and_English_resources_hold_the_same_keys()
    {
        var english = AccountNoticeMessages.All(EmailLanguage.En);
        var polish = AccountNoticeMessages.All(EmailLanguage.Pl);

        Assert.NotEmpty(english);
        Assert.Empty(english.Keys.Except(polish.Keys));
        Assert.Empty(polish.Keys.Except(english.Keys));
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void No_text_is_empty(string code) =>
        Assert.All(AccountNoticeMessages.All(EmailLanguages.Parse(code)), pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), pair.Key));

    [Fact]
    public void Placeholders_match_between_the_languages()
    {
        var english = AccountNoticeMessages.All(EmailLanguage.En);
        var polish = AccountNoticeMessages.All(EmailLanguage.Pl);

        foreach (var (key, text) in english)
        {
            Assert.Equal(Placeholders(text), Placeholders(polish[key]));
        }
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_missing_key_throws_instead_of_giving_an_empty_text(string code) =>
        Assert.Throws<InvalidOperationException>(() => AccountNoticeMessages.Get(EmailLanguages.Parse(code), "No_Such_Key"));

    [Fact]
    public void Polish_texts_are_Polish_not_the_English_fallback()
    {
        // The strict lookup reads the Polish file only: a Polish text equal to the English one would be a copy-paste.
        var english = AccountNoticeMessages.All(EmailLanguage.En);
        var polish = AccountNoticeMessages.All(EmailLanguage.Pl);
        var same = english.Where(pair => pair.Value == polish[pair.Key]).Select(pair => pair.Key).Order().ToArray();

        // Words that are the same in both languages.
        Assert.Equal(["Role_Administrator"], same);
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public async Task What_a_person_writes_is_encoded_in_the_html(string language)
    {
        const string Evil = "<script>alert(1)</script>";
        var blocked = await AccountNoticeGoldenTests.RenderAsync(AccountNoticeGoldenTests.Notice(
            AccountNoticeKind.Blocked, language, name: "<img src=x onerror=alert(2)>", reason: Evil));
        var changed = await AccountNoticeGoldenTests.RenderAsync(AccountNoticeGoldenTests.Notice(
            AccountNoticeKind.EmailChanged, language, detail: "<i>x</i>@example.com", securityUrl: "https://x.test/?a=\"><script>alert(3)</script>"));
        var signIn = await AccountNoticeGoldenTests.RenderAsync(AccountNoticeGoldenTests.Notice(
            AccountNoticeKind.NewSignIn, language, actionUrl: "https://fr-tech.pl/s", date: new DateTime(2026, 12, 15, 17, 0, 0, DateTimeKind.Utc),
            browser: "<b>Fox</b>", os: "<u>OS</u>", securityUrl: "https://x.test/?a=\"><script>alert(4)</script>", userId: Guid.NewGuid()));

        foreach (var mail in new[] { blocked, changed, signIn })
        {
            var html = mail[mail.IndexOf("===== HTML =====", StringComparison.Ordinal)..mail.IndexOf("===== TEXT =====", StringComparison.Ordinal)];
            Assert.DoesNotContain("<script>", html);
            Assert.DoesNotContain("<img src=x", html);
            Assert.DoesNotContain("<b>Fox", html);
            Assert.DoesNotContain("<i>x</i>", html);
            Assert.DoesNotContain("\"><script", html);
        }

        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", blocked);
    }

    private static string Placeholders(string? text) =>
        string.Join(",", System.Text.RegularExpressions.Regex.Matches(text ?? "", @"\{\d+\}").Select(m => m.Value).Order());
}
