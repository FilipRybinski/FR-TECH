namespace Mailer.Infrastructure.Mailbox.Rendering;

/// <summary>Templates from Mailbox/Templates (rules: docs/DESIGN.md § 5), embedded in this assembly (HTML + text each).</summary>
internal enum EmailTemplate
{
    Base,
    ResetPassword,
    Notification,
    CollectionEndReminder,
}

internal static class EmailTemplateNames
{
    public static string FileName(this EmailTemplate template) => template switch
    {
        EmailTemplate.Base => "base",
        EmailTemplate.ResetPassword => "reset-password",
        EmailTemplate.Notification => "notification",
        EmailTemplate.CollectionEndReminder => "collection-end-reminder",
        _ => throw new ArgumentOutOfRangeException(nameof(template), template, null),
    };
}
