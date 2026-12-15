using System.Security.Cryptography;
using System.Text.Json;
using Identity.Application.Security;
using Microsoft.AspNetCore.DataProtection;

namespace Identity.Infrastructure.Security;

internal sealed class SecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("Identity.TwoFactorSecret.v1");

    public string Protect(string value) => _protector.Protect(value);

    public string? Unprotect(string value)
    {
        try
        {
            return _protector.Unprotect(value);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

internal sealed class SignInCodeKeys(IDataProtectionProvider provider) : ISignInCodeKeys
{
    // Its own purpose: not the one of the TOTP secrets (Identity.TwoFactorSecret.v1).
    private readonly IDataProtector _protector = provider.CreateProtector("Identity.SignInCodeKey.v1");

    public string Protect(byte[] key) => Convert.ToBase64String(_protector.Protect(key));

    public byte[]? Unprotect(string value)
    {
        try
        {
            return _protector.Unprotect(Convert.FromBase64String(value));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return null;
        }
    }
}

internal sealed class SignInTickets(IDataProtectionProvider provider) : ISignInTickets
{
    public string Issue(SignInTicketPurpose purpose, SignInTicket ticket, TimeSpan lifetime) =>
        Protector(purpose).Protect(JsonSerializer.Serialize(ticket), lifetime);

    public SignInTicket? Read(SignInTicketPurpose purpose, string value)
    {
        try
        {
            return JsonSerializer.Deserialize<SignInTicket>(Protector(purpose).Unprotect(value));
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    // One purpose string per ticket kind: a two-step ticket is never accepted as a reactivation one.
    private ITimeLimitedDataProtector Protector(SignInTicketPurpose purpose) =>
        provider.CreateProtector($"Identity.SignInTicket.{purpose}.v1").ToTimeLimitedDataProtector();
}
