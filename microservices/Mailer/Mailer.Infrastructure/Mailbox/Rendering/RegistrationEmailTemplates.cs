using Mailer.Infrastructure.Mailbox.Resources;

namespace Mailer.Infrastructure.Mailbox.Rendering;

internal static class RegistrationEmailTemplates
{
    public static RenderedEmail RenderAccountExists(IEmailTemplateRenderer renderer, EmailLanguage language,
        string? signInUrl, string? resetUrl) =>
        Render(renderer, language, "AccountExists", RequirePageUrl(signInUrl), RequirePageUrl(resetUrl));

    /// <summary>The link is issued by Identity for the delivery attempt. It is not a field of a queued registration message.</summary>
    public static RenderedEmail RenderSignUpLink(IEmailTemplateRenderer renderer, EmailLanguage language, Uri issuedLink) =>
        Render(renderer, language, "SignUpLink", issuedLink.AbsoluteUri);

    private static RenderedEmail Render(IEmailTemplateRenderer renderer, EmailLanguage language, string kind,
        string primaryUrl, string? secondaryUrl = null)
    {
        string Text(string suffix) => AccountNoticeMessages.Get(language, $"{kind}_{suffix}");
        var title = Text("Title");
        return renderer.Render(EmailTemplate.Base, language, title, new Dictionary<string, object?>
        {
            ["preheader"] = Text("Body"),
            ["title"] = title,
            ["paragraphs"] = new[] { Text("Body") },
            ["cta_url"] = primaryUrl,
            ["cta_label"] = Text("Cta"),
            ["secondary_cta_url"] = secondaryUrl,
            ["secondary_cta_label"] = secondaryUrl is null ? null : Text("SecondaryCta"),
            ["note"] = secondaryUrl is null ? Text("Validity") : null,
            ["footer_reason"] = AccountNoticeMessages.Get(language, secondaryUrl is null ? "Common_IgnoreNote" : "Common_MistakeNote"),
        });
    }

    private static string RequirePageUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttps && !(url.IsLoopback && url.Scheme == Uri.UriSchemeHttp))
            || url.Query.Length != 0 || url.Fragment.Length != 0 || url.UserInfo.Length != 0)
        {
            throw new InvalidOperationException("The existing-account notice requires ordinary sign-in and reset pages.");
        }

        return url.AbsoluteUri;
    }
}
