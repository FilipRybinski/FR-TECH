using Identity.Core.DTO;

namespace Identity.Application.Security;

public interface IAuthenticator
{
    /// <param name="accessStamp">The user's current access stamp, written into the token (decision D2).</param>
    /// <param name="deniedModules">Modules taken away from the user, written as <c>denied_module</c> claims.</param>
    /// <param name="sessionId">The sign-in (token family) the token belongs to, written as <c>session_id</c> (D-U7; not <c>sid</c>, which JWT handlers remap).</param>
    JwtDto CreateToken(Guid id, string role, Guid accessStamp, IEnumerable<string> deniedModules, Guid? sessionId);
}
