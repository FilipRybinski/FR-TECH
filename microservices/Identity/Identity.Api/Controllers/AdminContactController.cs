using Identity.Core.Configuration;
using Identity.Core.DTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Identity.Api.Controllers;

[ApiController]
[Route("Identity/Contact")]
[ResponseCache(Duration = 300, Location = ResponseCacheLocation.Any)]
public sealed class AdminContactController(IOptionsSnapshot<AdminContactConfiguration> options) : ControllerBase
{
    /// <summary>The address of the "Napisz do administratora" link. 200 <c>{ email }</c>, <c>email</c> null when none is configured.</summary>
    [AllowAnonymous]
    [HttpGet("Admin")]
    public ActionResult<AdminContactDto> Admin() =>
        Ok(new AdminContactDto(string.IsNullOrWhiteSpace(options.Value.Email) ? null : options.Value.Email.Trim()));
}
