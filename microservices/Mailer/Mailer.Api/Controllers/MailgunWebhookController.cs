using Mailer.Core.Abstractions;
using Mailer.Infrastructure.Webhooks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Mailer.Api.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[AllowAnonymous]
[Route("Mailer/webhooks/mailgun")]
public sealed class MailgunWebhookController(MailgunWebhook webhook, IMailgunDeliveries deliveries) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Record(MailgunWebhookRequest request, CancellationToken cancellationToken)
    {
        if (!webhook.IsConfigured) return StatusCode(StatusCodes.Status503ServiceUnavailable);
        var delivery = webhook.ReadDelivery(request);
        if (delivery is null) return StatusCode(StatusCodes.Status406NotAcceptable);

        await deliveries.RecordAsync(delivery, cancellationToken);
        return Ok();
    }
}
