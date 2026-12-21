using Mailer.Core.Configuration;
using Mailer.Infrastructure.Mailbox;
using Mailer.Infrastructure.Mailbox.Rendering;
using Microsoft.Extensions.Options;

namespace FrTech.Mailer.Tests.Unit;

/// <summary>The recipient is always exactly the one address given: never parsed into a name, a list or extra recipients.</summary>
public class EmailComposerTests
{
    private static readonly EmailComposer Composer =
        new(Options.Create(new MailboxConfiguration { SenderName = "FR-TECH", SenderAddress = "no-reply@fr-tech.pl" }));

    [Fact]
    public void A_plain_address_is_one_mailbox_without_a_display_name()
    {
        var message = Composer.Compose("anna@example.com", new RenderedEmail("Subject", "<p>Hi</p>", "Hi"));

        var mailbox = Assert.IsType<MimeKit.MailboxAddress>(Assert.Single(message.To));
        Assert.Equal((string.Empty, "anna@example.com"), (mailbox.Name, mailbox.Address));
        Assert.Empty(message.Cc);
        Assert.Empty(message.Bcc);
    }

    [Theory]
    [InlineData("Anna <anna@example.com>")]
    [InlineData("anna@example.com, evil@example.org")]
    [InlineData("\"anna@example.com\" <evil@example.org>")]
    [InlineData("anna@example.com;evil@example.org")]
    public void A_name_and_address_form_or_a_list_is_never_split_into_recipients_it_is_refused(string recipient) =>
        Assert.ThrowsAny<Exception>(() => Composer.Compose(recipient, new RenderedEmail("Subject", "<p>Hi</p>", "Hi")));
}
