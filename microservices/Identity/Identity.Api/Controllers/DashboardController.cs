using System.Security.Claims;
using Identity.Application.Dashboard;
using Identity.Core.DTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shared.Core.Abstractions;
using Shared.Core.Policies;

namespace Identity.Api.Controllers;

/// <summary>
/// Dashboard tiles of the signed-in user (docs/ARCHITECTURE.md § 4). A separate resource, read only on the dashboard,
/// so it does not grow the sign-in response. Module access is not checked: the frontend hides tiles without access.
/// </summary>
[ApiController]
[Route("Identity/Dashboard")]
[Authorize(Policy = AuthPolicies.External)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DashboardController(
    IQueryHandler<GetDashboardLayout, DashboardLayoutDto> getHandler,
    IQueryHandler<SaveDashboardLayout, DashboardLayoutDto> saveHandler) : ControllerBase
{
    /// <summary>12 tiles in two layouts take about 2 KB; the limit stops a large body before it is parsed.</summary>
    private const int MaxSaveBytes = 16 * 1024;

    /// <summary>Saved layout; nothing saved → <c>{ version: 0, desktop: [], mobile: null, updatedAt: null }</c>.</summary>
    [HttpGet]
    public async Task<ActionResult<DashboardLayoutDto>> Get(CancellationToken cancellationToken) =>
        Ok(await getHandler.HandleAsync(new GetDashboardLayout(UserId), cancellationToken));

    /// <summary>
    /// Replaces the layout. 409 <c>DASHBOARD_CONFLICT</c> when <c>version</c> is not the current one (another device saved);
    /// 400 <c>VALIDATION_FAILED</c> with <c>InvalidValue</c>, <c>TILES_OVERLAP</c>, <c>TOO_MANY_TILES</c>, <c>UNKNOWN_MODULE</c>
    /// on <c>desktop</c> / <c>mobile</c>.
    /// </summary>
    [HttpPut]
    [RequestSizeLimit(MaxSaveBytes)]
    public async Task<ActionResult<DashboardLayoutDto>> Save(SaveDashboardLayoutRequest request, CancellationToken cancellationToken) =>
        Ok(await saveHandler.HandleAsync(
            new SaveDashboardLayout(UserId, request.Version, request.Desktop, request.Mobile), cancellationToken));

    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)
                                      ?? throw new InvalidOperationException("Missing user id claim."));
}
