using Identity.Application.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shared.Core.Abstractions;
using Shared.Core.Access;
using Shared.Core.Policies;

namespace Identity.Api.Controllers;

/// <summary>For services starting up: recent access changes, so they refuse stale session tokens at once (decision D2).</summary>
[ApiController]
[Route("Identity/internal/access-changes")]
[Authorize(Policy = AuthPolicies.Internal)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalAccessController(IQueryHandler<GetAccessChanges, IReadOnlyList<UserAccessChanged>> handler) : ControllerBase
{
    /// <param name="since">UTC; the caller asks for one token lifetime back.</param>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<UserAccessChanged>>> Get([FromQuery] DateTime since, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetAccessChanges(since.ToUniversalTime()), cancellationToken));
}
