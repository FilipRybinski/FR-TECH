using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using PhotoDrop.Core.Configuration;
using PhotoDrop.Core.Enums;
using PhotoDrop.Core.Storage;
using PhotoDrop.Infrastructure.Storage;

namespace PhotoDrop.Api.Controllers;

/// <summary>
/// Development only (SPIKE B-0): the consent screen and the resumable upload endpoint of the fake clouds. Outside
/// Development there is no <see cref="FakeStorageStore"/> and every action answers 404.
/// </summary>
[ApiController]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("PhotoDrop/dev")]
public sealed partial class DevFakeStorageController(IServiceProvider services, IWebHostEnvironment environment) : ControllerBase
{
    private FakeStorageStore? Store => environment.IsDevelopment() ? services.GetService<FakeStorageStore>() : null;

    /// <summary>A plain consent page: allow, allow with a too wide scope (tests SCOPE_MISMATCH), or deny.</summary>
    [HttpGet("fake-oauth/{provider}/authorize")]
    public IActionResult Authorize(string provider, [FromQuery] string state, [FromQuery(Name = "redirect_uri")] string redirectUri,
        [FromServices] IOptions<PhotoDropConfiguration> options)
    {
        var callback = $"{options.Value.PublicBaseUrl}/PhotoDrop/connections/{provider}/callback";
        if (Store is null || provider != StorageProviderKey.Google.ToValue() || redirectUri != callback
            || options.Value.Providers.Google is not { Enabled: true, UseFake: true })
        {
            return NotFound();
        }

        string Link(string query) => WebUtility.HtmlEncode($"{callback}?{query}&state={Uri.EscapeDataString(state)}");
        var html = $$"""
            <!DOCTYPE html>
            <html lang="pl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <title>Fake {{WebUtility.HtmlEncode(provider)}}: zgoda</title>
            <style>body{font-family:system-ui;max-width:420px;margin:48px auto;padding:0 16px}a{display:block;margin:12px 0;padding:12px;
            border-radius:8px;text-align:center;text-decoration:none;border:1px solid #888;color:inherit}a.allow{background:#2563eb;color:#fff}</style>
            </head><body>
            <h1>Fake {{WebUtility.HtmlEncode(provider)}}</h1>
            <p>Aplikacja FR-TECH prosi o dostęp tylko do własnego folderu (środowisko deweloperskie, bez prawdziwej chmury).</p>
            <a class="allow" id="allow" href="{{Link($"code={FakeStorageProvider.AllowCode}")}}">Zezwól</a>
            <a id="allow-wide" href="{{Link($"code={FakeStorageProvider.WideScopeCode}")}}">Zezwól (za szeroki zakres)</a>
            <a id="deny" href="{{Link("error=access_denied")}}">Odmów</a>
            </body></html>
            """;
        return Content(html, "text/html; charset=utf-8");
    }

    /// <summary>
    /// Google's resumable protocol: <c>Content-Range: bytes a-b/total</c> appends, <c>bytes */total</c> asks for the state;
    /// 308 with <c>Range</c> while incomplete, 200 when done.
    /// </summary>
    [HttpPut("fake-storage/{sessionId}")]
    [RequestSizeLimit(600L * 1024 * 1024)]
    public async Task<IActionResult> Upload(string sessionId, CancellationToken cancellationToken)
    {
        if (Store is not { } store || !store.SessionExists(sessionId))
        {
            return NotFound();
        }

        if (store.IsBlocked(sessionId))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var length = Request.ContentLength ?? 0;
        var range = Request.Headers.ContentRange.ToString();
        long offset = 0;
        long? total = null;
        if (range.Length > 0)
        {
            var match = RangePattern().Match(range);
            if (!match.Success)
            {
                return BadRequest();
            }

            if (match.Groups["first"].Success)
            {
                offset = long.Parse(match.Groups["first"].Value);
            }
            else
            {
                return Progress(store.Received(sessionId), match.Groups["total"].Value);
            }

            total = match.Groups["total"].Value == "*" ? null : long.Parse(match.Groups["total"].Value);
        }

        try
        {
            var result = await store.ReceiveAsync(sessionId, offset, length, total ?? offset + length, Request.Body, cancellationToken);
            return result.Completed ? Ok(new { completed = true, size = result.ReceivedBytes }) : Progress(result.ReceivedBytes, null);
        }
        catch (StorageException)
        {
            return BadRequest();
        }
    }

    private IActionResult Progress(long received, string? total)
    {
        if (total is not null && total != "*" && long.TryParse(total, out var size) && received >= size)
        {
            return Ok(new { completed = true, size = received });
        }

        if (received > 0)
        {
            Response.Headers["Range"] = $"bytes=0-{received - 1}";
        }

        return StatusCode(308);
    }

    [GeneratedRegex(@"^bytes (?:(?<first>\d+)-(?<last>\d+)|\*)/(?<total>\d+|\*)$")]
    private static partial Regex RangePattern();
}
