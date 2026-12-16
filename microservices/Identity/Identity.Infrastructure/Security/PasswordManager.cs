using Identity.Application.Security;
using Identity.Core.Entities;
using Microsoft.AspNetCore.Identity;

namespace Identity.Infrastructure.Security;

internal sealed class PasswordManager : IPasswordManager
{
    // Length of the part that describes the cost: marker, PRF, iteration count, salt length.
    private const int CostDescriptionLength = 13;

    private readonly IPasswordHasher<_Identity> _passwordHasher;

    // Hash compared against when there is no stored hash, so that case costs one check at the current cost.
    // Created here, never lazily, so that the first request does not pay for it.
    private readonly string _dummyHash;
    private readonly byte[] _dummyDescription;
    private readonly int _dummyLength;

    public PasswordManager(IPasswordHasher<_Identity> passwordHasher)
    {
        _passwordHasher = passwordHasher;
        _dummyHash = passwordHasher.HashPassword(null!, Guid.NewGuid().ToString());
        var decoded = Decode(_dummyHash)!;
        _dummyLength = decoded.Length;
        _dummyDescription = decoded[..Math.Min(CostDescriptionLength, decoded.Length)];
    }

    public string Secure(string password) => _passwordHasher.HashPassword(null!, password);

    // Every call costs the work of one check at the current cost, or two checks when the stored hash was made
    // with another cost (an old format): the real check, then one against the dummy. The caller learns nothing
    // from the number of checks about the account, only about the age of the stored hash.
    public PasswordVerification Verify(string password, string? securedPassword)
    {
        if (securedPassword is null)
        {
            _passwordHasher.VerifyHashedPassword(null!, _dummyHash, password);
            return PasswordVerification.Failed;
        }

        var result = _passwordHasher.VerifyHashedPassword(null!, securedPassword, password);
        if (!HasCurrentCost(securedPassword))
        {
            _passwordHasher.VerifyHashedPassword(null!, _dummyHash, password);
        }

        return result switch
        {
            PasswordVerificationResult.Success => PasswordVerification.Success,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordVerification.SuccessRehashNeeded,
            _ => PasswordVerification.Failed
        };
    }

    private bool HasCurrentCost(string securedPassword)
    {
        var decoded = Decode(securedPassword);
        return decoded is not null
            && decoded.Length == _dummyLength
            && decoded.AsSpan(0, Math.Min(CostDescriptionLength, decoded.Length)).SequenceEqual(_dummyDescription);
    }

    private static byte[]? Decode(string value)
    {
        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
