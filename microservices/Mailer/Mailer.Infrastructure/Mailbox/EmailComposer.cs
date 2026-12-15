using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox.Rendering;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Mailer.Infrastructure.Mailbox;

internal interface IEmailComposer
{
    MimeMessage Compose(string recipientEmail, RenderedEmail email);
}

internal sealed class EmailComposer(IOptions<MailboxConfiguration> options) : IEmailComposer
{
    public MimeMessage Compose(string recipientEmail, RenderedEmail email)
    {
        var configuration = options.Value;
        var senderAddress = string.IsNullOrWhiteSpace(configuration.SenderAddress) ? configuration.Login : configuration.SenderAddress;

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(configuration.SenderName, senderAddress));
        // Never parsed: "Name <a@b.pl>" or a list would make the library read display name and extra recipients out of the
        // address. The value is taken as the one plain address it must be (Identity accepts only plain addresses).
        message.To.Add(new MailboxAddress(string.Empty, recipientEmail));
        message.Subject = email.Subject;
        // Text first, HTML last: clients show the last part they can display.
        message.Body = new BodyBuilder { TextBody = email.Text, HtmlBody = email.Html }.ToMessageBody();
        return message;
    }
}
