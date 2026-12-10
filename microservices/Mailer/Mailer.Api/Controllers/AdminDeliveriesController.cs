using Mailer.Core.Abstractions;
using Mailer.Core.DTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shared.Core.Policies;

namespace Mailer.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("Mailer/admin/deliveries")]
public sealed class AdminDeliveriesController(IMailgunDeliveries deliveries) : ControllerBase
{
    /// <summary>Latest delivery events for the admin panel, newest first.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MailgunDeliveryDto>>> List(CancellationToken cancellationToken) =>
        Ok(await deliveries.ListRecentAsync(cancellationToken));
}
