using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.Services;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.DTO;
using Shared.Core.Abstractions;
using Shared.Core.Policies;
using System.Security.Claims;

namespace PhotoDrop.Api.Controllers;

/// <summary>Wizard step 2 (§ 3.3, § 4.3): clouds, OAuth, the chosen folder and the obligatory connection test.</summary>
[Route("PhotoDrop")]
public sealed class ConnectionsController : PhotoDropControllerBase
{
    [HttpGet("providers")]
    public async Task<ActionResult<IReadOnlyList<ProviderDto>>> GetProviders(
        [FromServices] IQueryHandler<GetProviders, IReadOnlyList<ProviderDto>> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetProviders(), cancellationToken));

    /// <summary>Address of the consent screen (PKCE S256, state for 10 minutes); the browser goes there.</summary>
    [HttpPost("connections/{provider}/start")]
    public async Task<ActionResult<AuthorizationUrlDto>> Start(string provider, [FromBody] StartConnectionRequest? request,
        [FromServices] IQueryHandler<StartConnection, AuthorizationUrlDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new StartConnection(UserId, provider, request?.ReturnTo, request?.EventId), cancellationToken));

    /// <summary>
    /// Return from the cloud's consent screen. Anonymous (the cookie may not come along on a cross-site redirect): the
    /// one-time state names the user; when a session is there and belongs to someone else, the connection is refused.
    /// Always redirects to the app.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("connections/{provider}/callback")]
    public async Task<IActionResult> Callback(string provider, [FromQuery] string? code, [FromQuery] string? state,
        [FromQuery] string? error, [FromServices] IQueryHandler<CompleteConnection, string> handler,
        [FromServices] IOptions<PhotoDropConfiguration> options, CancellationToken cancellationToken)
    {
        var session = await HttpContext.AuthenticateAsync(AuthPolicies.External);
        Guid? signedIn = session.Succeeded && Guid.TryParse(session.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : null;
        var path = await handler.HandleAsync(new CompleteConnection(provider, code, state, error, signedIn), cancellationToken);
        return Redirect(options.Value.AppOrigin.TrimEnd('/') + path);
    }

    [HttpGet("pending-connections/{id:guid}")]
    public async Task<ActionResult<PendingConnectionDto>> Get(Guid id,
        [FromServices] IQueryHandler<GetPendingConnection, PendingConnectionDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetPendingConnection(UserId, id), cancellationToken));

    [HttpPut("pending-connections/{id:guid}/folder")]
    public async Task<ActionResult<PendingConnectionDto>> ChooseFolder(Guid id, [FromBody] ChooseFolderRequest request,
        [FromServices] IQueryHandler<ChooseFolder, PendingConnectionDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ChooseFolder(UserId, id, request.Mode, request.FolderId, request.Name), cancellationToken));

    [HttpGet("pending-connections/{id:guid}/folders")]
    public async Task<ActionResult<IReadOnlyList<OwnFolderDto>>> Folders(Guid id,
        [FromServices] IQueryHandler<ListOwnFolders, IReadOnlyList<OwnFolderDto>> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new ListOwnFolders(UserId, id), cancellationToken));

    [HttpGet("pending-connections/{id:guid}/quota")]
    public async Task<ActionResult<QuotaDto>> Quota(Guid id, [FromServices] IQueryHandler<GetQuota, QuotaDto> handler,
        CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new GetQuota(UserId, id), cancellationToken));

    /// <summary>"Anuluj" in the wizard: the token is revoked (by the rule) and deleted.</summary>
    [HttpDelete("pending-connections/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromServices] ICommandHandler<DeletePendingConnection> handler,
        CancellationToken cancellationToken)
    {
        await handler.HandleAsync(new DeletePendingConnection(UserId, id), cancellationToken);
        return NoContent();
    }

    /// <summary>Steps 1–3 of the test on the server, then the browser sends the test image (step 4).</summary>
    [HttpPost("pending-connections/{id:guid}/test")]
    public async Task<ActionResult<TestStartDto>> StartTest(Guid id, [FromBody] StartTestRequest? request,
        [FromServices] IQueryHandler<StartConnectionTest, TestStartDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new StartConnectionTest(UserId, TestTarget.Pending, id, request?.Size), cancellationToken));

    [HttpPost("pending-connections/{id:guid}/test/{testId:guid}/complete")]
    public async Task<ActionResult<TestResultDto>> CompleteTest(Guid id, Guid testId, [FromBody] CompleteTestRequest request,
        [FromServices] IQueryHandler<CompleteConnectionTest, TestResultDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new CompleteConnectionTest(UserId, TestTarget.Pending, id, testId, request.BrowserOk,
            request.DurationMs), cancellationToken));

    [HttpPut("pending-connections/{id:guid}/test/{testId:guid}/chunks")]
    [RequestSizeLimit(ConnectionTester.MaxTestSize + 1024)]
    public async Task<ActionResult<UploadProgressDto>> TestChunk(Guid id, Guid testId, [FromQuery] long offset,
        [FromServices] IQueryHandler<UploadTestChunk, UploadProgressDto> handler, CancellationToken cancellationToken) =>
        Ok(await handler.HandleAsync(new UploadTestChunk(UserId, TestTarget.Pending, id, testId, offset, Request.Body,
            Request.ContentLength ?? 0), cancellationToken));
}
