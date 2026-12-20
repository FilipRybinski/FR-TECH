using System.Security.Cryptography;
using System.Text.Json;
using Identity.Application.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;

namespace Identity.Infrastructure.Security;

/// <summary>
/// The re-authentication proof as a signed, encrypted, HttpOnly cookie: nothing is stored on the server, so it needs no
/// table. The expiry is inside the payload (checked by <see cref="ReauthProofs"/>, so "expired" can be told from "none").
/// A <c>__Host-</c> cookie: secure, no domain, path <c>/</c>; it does not leave the browser it was made in.
/// </summary>
internal sealed class ReauthCookie(IHttpContextAccessor accessor, IDataProtectionProvider provider) : IReauthCookie
{
    internal const string Name = "__Host-frtech-reauth";

    private readonly IDataProtector _protector = provider.CreateProtector("Identity.ReauthProof.v1");

    private HttpContext Context => accessor.HttpContext ?? throw new InvalidOperationException("No active HTTP request.");

    public ReauthProof? Read()
    {
        // A proof set earlier in this request (a confirming step) is the one the next check sees.
        if (Context.Items.TryGetValue(Name, out var current))
        {
            return current as ReauthProof;
        }

        if (!Context.Request.Cookies.TryGetValue(Name, out var value) || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ReauthProof>(_protector.Unprotect(value));
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    public void Set(ReauthProof proof)
    {
        Context.Items[Name] = proof;
        Context.Response.Cookies.Append(Name, _protector.Protect(JsonSerializer.Serialize(proof)), Options(proof.ExpiresAt));
    }

    public void Remove()
    {
        Context.Items[Name] = null;
        Context.Response.Cookies.Append(Name, string.Empty, Options(DateTime.UnixEpoch));
    }

    private static CookieOptions Options(DateTime expiresAt) => new()
    {
        // The proof is valid for ten minutes at most; the cookie goes with it.
        Expires = new DateTimeOffset(DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc)),
        HttpOnly = true,
        Secure = true,
        IsEssential = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
    };
}
